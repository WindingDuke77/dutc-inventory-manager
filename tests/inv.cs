using System.Collections.Generic;
using Sandbox.ModAPI.Ingame;
using VRage;
using VRage.Game;
using VRage.Game.ModAPI.Ingame;
using PBRender;

namespace PB_inv
{
    // Sample state for DUTC Inventory Manager previews. Runs the script's own drawing code.
    public partial class Program
    {
        public static string[] PreviewScreens = { "main", "inv", "chain", "craft", "warn", "act" };

        static IMyTerminalBlock Cargo(double fill)
        {
            var inv = Fake.Make<IMyInventory>("CurrentVolume", (MyFixedPoint)(float)(fill * 15.625), "MaxVolume", (MyFixedPoint)15.625f);
            return Fake.MakeWith<IMyTerminalBlock>((n, a) => n == "GetInventory" ? inv : null, "CustomName", "Cargo");
        }
        static List<T> N<T>(int n) { var l = new List<T>(); for (int i = 0; i < n; i++) l.Add(Fake.Make<T>()); return l; }
        static MyDefinitionId Id(string s) { return new MyDefinitionId(default(VRage.ObjectBuilders.MyObjectBuilderType), VRage.Utils.MyStringHash.GetOrCompute(s)); }

        // two pods docked at one base, this PB on pod A: "unload" fills the base, never pod B (EBALL360)
        static IMyCubeGrid Grid(string name, bool station)
        {
            return Fake.MakeWith<IMyCubeGrid>((n, a) => n == "IsSameConstructAs" ? (object)(((IMyCubeGrid)a[0]).CustomName == name) : null, "CustomName", name, "IsStatic", station);
        }
        void PodCheck()
        {
            var ore = MyItemType.MakeOre("Iron");
            var log = new List<string>();
            System.Func<string, IMyCubeGrid, bool, long, IMyTerminalBlock> box = (name, grid, holdsOre, id) =>
            {
                var inv = Fake.MakeWith<IMyInventory>((n, a) =>
                {
                    if (n == "GetItems" && holdsOre) { ((List<MyInventoryItem>)a[0]).Add(new MyInventoryItem(ore, 1, (MyFixedPoint)100)); return true; }
                    if (n == "TransferItemTo") { log.Add(((IMyInventory)a[0]).Owner.EntityId.ToString()); return true; }
                    return n == "CanItemsBeAdded" || n == "CanTransferItemTo" ? (object)true : null;
                }, "MaxVolume", (MyFixedPoint)10f, "CurrentVolume", (MyFixedPoint)1f, "Owner", Fake.Make<VRage.Game.ModAPI.Ingame.IMyEntity>("EntityId", id));
                return Fake.MakeWith<IMyCargoContainer>((n, a) => n == "GetInventory" ? inv : n == "IsSameConstructAs" ? (object)(grid.CustomName == "Pod A") : null,
                    "CustomName", name, "CubeGrid", grid, "EntityId", id);
            };
            var podA = Grid("Pod A", false); var podB = Grid("Pod B", false); var station = Grid("Base", true); var carrier = Grid("Carrier", false);
            var keep = allInv;
            foreach (var host in new[] { station, carrier })
            {
                // pod B is last in the list and named for the item: the old code picked it
                allInv = new List<IMyTerminalBlock> { box("Pod A Cargo", podA, true, 1), box("Host Cargo", host, false, 2), box("Pod B Ores", podB, false, 3) };
                mates.Clear(); mates.Add(host); convCache.Clear(); reachCache.Clear(); log.Clear();
                shipMode = 1; unIdx = 0; runStart = System.DateTime.UtcNow.AddMinutes(1);   // never Late() on a cold start
                if (!Unload() || log.Count != 1 || log[0] != "2") throw new System.Exception("pod unload self-check failed: went to " + string.Join(",", log));
                if (Mate(allInv[2])) throw new System.Exception("pod self-check failed: pod B counts as docked to pod A");
            }
            // "unload" sent while docking: the list is still from before the dock, so it waits for the next scan
            standby = true; allInv.RemoveRange(1, 2); convCache.Clear(); reachCache.Clear(); log.Clear();
            step = 3; Main("unload");
            if (shipMode != 1) throw new System.Exception("early unload self-check failed: gave up on a scan from before docking");
            runStart = System.DateTime.UtcNow.AddMinutes(1);
            scanPhase = 0; step = 0; DoStep(0);
            allInv = new List<IMyTerminalBlock> { box("Pod A Cargo", podA, true, 1), box("Host Cargo", station, false, 2) }; mates.Add(station);
            DoStep(3);
            if (shipMode != 0 || log.Count != 1 || log[0] != "2") throw new System.Exception("early unload self-check failed: did not unload after the scan");
            standby = false; step = scanPhase = scanPos = cycles = tick = 0; Me.CustomData = ""; warnings.Clear(); warnSet.Clear(); reachCache.Clear();
            allInv = keep; mates.Clear(); convCache.Clear(); shipMode = 0; unIdx = 0; actions.Clear();
        }

        // fill order: [P1] fills before [P2], untagged and [PMin] hand their ore up, and boxes without tags still split evenly (Lanski)
        static double[] held;
        static IMyTerminalBlock OreBox(string name, int i)
        {
            var ore = MyItemType.MakeOre("Iron");
            var inv = Fake.MakeWith<IMyInventory>((n, a) =>
            {
                if (n == "get_CurrentVolume") return (MyFixedPoint)held[i];
                if (n == "get_ItemCount") return held[i] > 0 ? 1 : 0;
                if (n == "GetItemAmount") return (MyFixedPoint)held[i];
                if (n == "GetItems") { if (held[i] > 0) ((List<MyInventoryItem>)a[0]).Add(new MyInventoryItem(ore, 1, (MyFixedPoint)held[i])); return Fake.Handled; }
                if (n == "TransferItemTo")
                {
                    int d = (int)((IMyInventory)a[0]).Owner.EntityId;
                    double m = System.Math.Min(held[i], 100 - held[d]);
                    if (a.Length > 4 && a[4] != null) m = System.Math.Min(m, (double)(MyFixedPoint)a[4]);
                    held[i] -= m; held[d] += m; return true;
                }
                return n == "CanItemsBeAdded" ? (object)(held[i] < 100) : n == "CanTransferItemTo" || n == "IsConnectedTo" ? (object)true : null;
            }, "MaxVolume", (MyFixedPoint)100f, "Owner", Fake.Make<VRage.Game.ModAPI.Ingame.IMyEntity>("EntityId", (long)i));
            return Fake.MakeWith<IMyCargoContainer>((n, a) => n == "GetInventory" ? inv : n == "IsSameConstructAs" ? (object)true : null,
                "CustomName", name, "CustomData", "", "EntityId", (long)i, "HasInventory", true, "InventoryCount", 1, "CubeGrid", Grid("Base", true),
                "BlockDefinition", new VRage.ObjectBuilders.SerializableDefinitionId(default(VRage.ObjectBuilders.MyObjectBuilderType), "LargeBlockLargeContainer"));
        }
        string FillCheck(string names, params double[] start)
        {
            held = start;
            scanBlocks = new List<IMyTerminalBlock>();
            foreach (var n in names.Split(',')) scanBlocks.Add(OreBox(n, scanBlocks.Count));
            allInv.Clear(); untagged.Clear(); convCache.Clear(); reachCache.Clear(); catCache.Clear();
            for (int c = 0; c < NCAT; c++) cats[c].Clear();
            scanPos = 0; scanPhase = 1; hadIce = hadGravel = false;
            for (int k = 0; k < 10; k++)
            {
                runStart = System.DateTime.UtcNow.AddMinutes(1); reachBudget = 99;
                if (k < 2) Scan(); else { sortIdx = 0; Sort(); Balance(); }
            }
            return string.Join(" ", System.Linq.Enumerable.Select(held, x => x.ToString("0")));
        }
        void FillOrderCheck()
        {
            foreach (var w in new[] { "Ores [P1]=1", "Ores P:2 (40%)=2", "Ores [p:3]=3", "Ores [PMax]=-1", "Ores [PMin]=2147483647", "Ores=2147483646", "Ores P1=2147483646", "MAP:4 Ores=2147483646" })
                if (OrderTag(w.Split('=')[0]) != int.Parse(w.Split('=')[1])) throw new System.Exception("fill order self-check failed: " + w + " read as " + OrderTag(w.Split('=')[0]));
            foreach (var w in new[] {
                FillCheck("Ores [PMin],Ores A,Ores P:2,Ores [P1]", 50, 70, 60, 20) + "|0 0 100 100",   // best first
                FillCheck("Ores 1,Ores 2,Ores 3", 90, 0, 0) + "|30 30 30",                             // no tags: even split as before
                FillCheck("Ores [P1] b,Ores,Ores [P1] a", 60, 20, 0) + "|40 0 40",                     // same tag: even split between the two
                FillCheck("Cargo Ores [P2],Ores [P1]", 30, 100) + "|30 100" })                         // full: the rest stays put
                if (w.Split('|')[0] != w.Split('|')[1]) throw new System.Exception("fill order self-check failed: got " + w.Replace("|", ", expected "));
            // bare metal names in a Special mean the ingot whatever was counted first, also with none in stock; Stone is the ore
            foreach (var w in new[] { "OI", "IO", "O" })
            {
                var seen = new List<MyInventoryItem>();
                foreach (var ch in w) foreach (var sub in new[] { "Iron", "Stone", "Tin" }) seen.Add(new MyInventoryItem(ch == 'O' ? MyItemType.MakeOre(sub) : MyItemType.MakeIngot(sub), 1, (MyFixedPoint)5));
                var inv = Fake.MakeWith<IMyInventory>((n, a) => { if (n == "GetItems") { ((List<MyInventoryItem>)a[0]).AddRange(seen); return Fake.Handled; } return null; });
                allInv = new List<IMyTerminalBlock> { Fake.MakeWith<IMyTerminalBlock>((n, a) => n == "GetInventory" ? inv : n == "IsSameConstructAs" ? (object)true : null, "CustomName", "Cargo", "InventoryCount", 1, "CubeGrid", Grid("Base", true)) };
                specials.Clear(); countPass = countPos = 0; runStart = System.DateTime.UtcNow.AddMinutes(1);
                if (!Count() || !byName["Iron"].Equals(MyItemType.MakeIngot("Iron")) || !byName["Stone"].Equals(MyItemType.MakeOre("Stone"))
                    || byName["Tin"].TypeId.EndsWith("_Ingot") != w.Contains("I"))
                    throw new System.Exception("metal name self-check failed on " + w + ": Iron is " + byName["Iron"] + ", Stone is " + byName["Stone"] + ", Tin is " + byName["Tin"]);
            }
            allInv.Clear(); scanBlocks.Clear(); untagged.Clear(); convCache.Clear(); reachCache.Clear(); catCache.Clear(); fillOrder.Clear(); warnings.Clear(); warnSet.Clear(); actions.Clear();
            stock.Clear(); craftStock.Clear(); byName.Clear(); scanPos = scanPhase = sortIdx = moved = 0; home = null; homeId = 0;
            for (int c = 0; c < NCAT; c++) cats[c].Clear();
        }

        public void Preview(string screen, IMyTextSurface s)
        {
            tick = 0; standby = false;

            // quota parsing self-check: a thousands separator must never shrink a quota
            // ("10,000D" read as 10 and melted the stock down to ten)
            string[] qv = { "10,000D", "1.500", "1 500 P", "100 P", "50000", "0D", "1,000,000", "250d" };
            double[] qw = { 10000, 1500, 1500, 100, 50000, 0, 1000000, 250 };
            string[] qm = { "D", "", "P", "P", "", "D", "", "D" };
            for (int qi = 0; qi < qv.Length; qi++)
            {
                double qWant; string qMods;
                ParseQuota(qv[qi], out qWant, out qMods);
                if (qWant != qw[qi] || qMods != qm[qi]) throw new System.Exception("ParseQuota self-check failed on " + qv[qi] + ": got " + qWant + " '" + qMods + "'");
            }
            // Others=0 self-check: a listed item must never be emptied out
            var sl = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase) { "Ingot/Uranium", "SteelPlate", "gravel" };
            if (!SpecialLists(sl, "Ingot", "Uranium") || SpecialLists(sl, "Ore", "Uranium") || !SpecialLists(sl, "Component", "SteelPlate")
                || !SpecialLists(sl, "Ingot", "Stone") || SpecialLists(sl, "Ore", "Stone")) throw new System.Exception("SpecialLists self-check failed");
            // pistol self-check: with only the gun seen in a queue, its magazine must not take the gun's
            // blueprint, and the gun must not take the magazine's (GitHub issue 1)
            // blueprint ids only parse once the game's type table is loaded
            if (!VRage.ObjectBuilders.MyObjectBuilderType.IsReady())
            {
                VRage.ObjectBuilders.MyObjectBuilderType.RegisterFromAssembly(typeof(VRage.Game.MyObjectBuilder_BlueprintDefinition).Assembly, true);
                // bottle item types, for the gas generator self-check
                VRage.ObjectBuilders.MyObjectBuilderType.RegisterFromAssembly(typeof(Sandbox.Common.ObjectBuilders.Definitions.MyObjectBuilder_GasContainerObject).Assembly, true);
            }
            var can = new HashSet<string> { "Position0020_FullAutoPistol", "Position0020_FullAutoPistolMagazine", "Position0500_ModPistol", "ModPistolMagazine" };
            var asm = Fake.MakeWith<IMyAssembler>((n, a) => n == "CanUseBlueprint" ? (object)can.Contains(((MyDefinitionId)a[0]).SubtypeName) : null);
            assemblers = new List<IMyAssembler> { asm }; distinctAsm = new List<IMyAssembler> { asm };
            MyDefinitionId got;
            foreach (var w in new[] { "FullAutoPistolItem=Position0020_FullAutoPistol", "FullAutoPistolMagazine=Position0020_FullAutoPistolMagazine",
                "AmmoMagazine/FullAutoPistolMagazine=Position0020_FullAutoPistolMagazine", "PhysicalGunObject/FullAutoPistolItem=Position0020_FullAutoPistol",
                "ModPistolItem=Position0500_ModPistol", "ModPistolMagazine=ModPistolMagazine" })
            {
                var p = w.Split('=');
                bpCache.Clear(); noBp.Clear(); learnedBps.Clear(); learnedBps.Add(Id("Position0020_FullAutoPistol")); learnedBps.Add(Id("Position0500_ModPistol"));
                if (BpState(p[0], out got, false) != 1 || got.SubtypeName != p[1]) throw new System.Exception("pistol self-check failed on " + p[0] + ": got " + got.SubtypeName);
            }
            bpCache.Clear(); noBp.Clear(); learnedBps.Clear(); learnedBps.Add(Id("ModPistolMagazine"));
            if (BpState("ModPistolItem", out got, false) == 1) throw new System.Exception("pistol self-check failed: gun took " + got.SubtypeName);
            bpCache.Clear(); learnedBps.Clear();
            // Industrial Overhaul self-check: its assemblers only know PO + the vanilla name (BanzaiBlitz)
            can = new HashSet<string> { "POSteelPlate", "POMotorComponent", "POMissile200mmHoming", "POEliteAutoPistol", "POElitePistolMagazine", "POWelder2", "PONATO_25x184mmMagazine",
                "POInteriorTurret_Mag_50rd", "PolymerToPlastic" };
            foreach (var w in new[] { "SteelPlate=POSteelPlate", "Motor=POMotorComponent", "Missile200mmHoming=POMissile200mmHoming", "ElitePistolItem=POEliteAutoPistol",
                "ElitePistolMagazine=POElitePistolMagazine", "Welder2Item=POWelder2", "NATO_25x184mm=PONATO_25x184mmMagazine",
                "AntiPersonnelTurret_Mag=POInteriorTurret_Mag_50rd", "Plastic=PolymerToPlastic" })
            {
                var p = w.Split('=');
                bpCache.Clear(); noBp.Clear();
                if (BpState(p[0], out got, false) != 1 || got.SubtypeName != p[1]) throw new System.Exception("PO blueprint self-check failed on " + p[0] + ": got " + got.SubtypeName);
            }
            // vanilla Food Processor: cooked meat has the words the other way round
            can = new HashSet<string> { "Position0010_CookMammalMeat", "Position0020_CookSpiderMeat" };
            foreach (var w in new[] { "MammalMeatCooked=Position0010_CookMammalMeat", "InsectMeatCooked=Position0020_CookSpiderMeat" })
            {
                var p = w.Split('=');
                bpCache.Clear(); noBp.Clear();
                if (BpState(p[0], out got, false) != 1 || got.SubtypeName != p[1]) throw new System.Exception("cooked meat self-check failed on " + p[0]);
            }
            bpCache.Clear();
            // disassembler self-check: an idle disassembler never gets crafting jobs or a mode switch (NotResponding)
            var calls = new List<string>();
            var dis = Fake.MakeWith<IMyAssembler>((n, a) => { if (n == "CanUseBlueprint") return true; calls.Add("dis " + n); return null; }, "Mode", MyAssemblerMode.Disassembly, "IsQueueEmpty", true);
            var asm2 = Fake.MakeWith<IMyAssembler>((n, a) => { if (n == "CanUseBlueprint") return true; calls.Add("asm " + n); return null; }, "Mode", MyAssemblerMode.Assembly, "IsQueueEmpty", true);
            assemblers = new List<IMyAssembler> { dis, asm2 }; ourDisAsm.Clear();
            QueueBp(Id("SteelPlate"), 10, false);
            if (dis.Mode != MyAssemblerMode.Disassembly || calls.Contains("dis AddQueueItem") || !calls.Contains("asm AddQueueItem"))
                throw new System.Exception("disassembler self-check failed: " + string.Join(", ", calls));
            // gas generator self-check with what Life'Tech's blocks accept: the stone separator and
            // the deuterium vaporizer feed themselves, the ice processor and a vanilla O2/H2
            // generator get ice from the script (Commander Wolf)
            var o2b = new MyItemType("MyObjectBuilder_OxygenContainerObject", "OxygenBottle");
            var h2b = new MyItemType("MyObjectBuilder_GasContainerObject", "HydrogenBottle");
            var gasGens = new Dictionary<string, MyItemType[]> {
                { "Separator", new[] { MyItemType.MakeOre("Stone"), MyItemType.MakeIngot("Stone"), o2b, h2b } },
                { "Vaporizer", new[] { MyItemType.MakeOre("Deuterium"), MyItemType.MakeOre("Deuterium1"), MyItemType.MakeOre("Deuterium2") } },
                { "Processor", new[] { MyItemType.MakeOre("Ice"), o2b, h2b } },
                { "OxygenGenerator", new[] { MyItemType.MakeOre("Ice"), o2b, h2b } },
                { "GasolineRefinery", new[] { MyItemType.MakeIngot("FuelOil") } } };   // Industrial Overhaul (BanzaiBlitz)
            foreach (var kv in gasGens)
            {
                var acc = kv.Value;
                var ginv = Fake.MakeWith<IMyInventory>((n, a) => {
                    if (n != "GetAcceptedItems") return null;
                    var f = a[1] as System.Func<MyItemType, bool>;
                    foreach (var t in acc) if (f == null || f(t)) ((List<MyItemType>)a[0]).Add(t);
                    return Fake.Handled; });
                var gen = Fake.MakeWith<IMyGasGenerator>((n, a) => n == "GetInventory" ? ginv : null, "BlockDefinition", new VRage.ObjectBuilders.SerializableDefinitionId(default(VRage.ObjectBuilders.MyObjectBuilderType), "GasGen_" + kv.Key));
                if (IceGen(gen) != (kv.Key == "Processor" || kv.Key == "OxygenGenerator")) throw new System.Exception("gas generator self-check failed on " + kv.Key);
            }
            // bottle tank self-check: a deuterium tank takes no bottles, each bottle goes to its own gas
            var tankList = new List<IMyGasTank>();
            foreach (var tn in new[] { "LG_Large_DeuteriumTank", "LargeHydrogenTank", "OxygenTankSmall" })
            {
                string takes = tn.Contains("Deuterium") ? "" : tn.Contains("Hydrogen") ? "HydrogenBottle" : "OxygenBottle";
                var tinv = Fake.MakeWith<IMyInventory>((n, a) => n == "CanItemsBeAdded" ? (object)(((MyItemType)a[1]).SubtypeId == takes) : null, "MaxVolume", (MyFixedPoint)1);
                tankList.Add(Fake.MakeWith<IMyGasTank>((n, a) => n == "GetInventory" ? tinv : null, "FilledRatio", 0.5,
                    "BlockDefinition", new VRage.ObjectBuilders.SerializableDefinitionId(default(VRage.ObjectBuilders.MyObjectBuilderType), tn)));
            }
            tanks = tankList;
            if (FindTank(o2b) != tankList[2] || FindTank(h2b) != tankList[1]) throw new System.Exception("bottle tank self-check failed");
            PodCheck();
            FillOrderCheck();
            // locked blocks self-check: the Terraforming Mod's ice and seed machines keep what they hold,
            // its Sequester Plant makes stone and still gets emptied (Align)
            scanBlocks = new List<IMyTerminalBlock>();
            foreach (var sn in new[] { "ElectrolysisPlant", "IceFurnace", "SeedBank", "SequesterPlant" })
                scanBlocks.Add(Fake.Make<IMyFunctionalBlock>("HasInventory", true, "CustomName", sn == "SeedBank" ? "Seeds 1" : "Machine", "CustomData", "",
                    "BlockDefinition", new VRage.ObjectBuilders.SerializableDefinitionId(default(VRage.ObjectBuilders.MyObjectBuilderType), sn)));
            allInv.Clear(); scanPos = 0; scanPhase = 1;
            Scan();
            if (allInv.Count != 1 || allInv[0].BlockDefinition.SubtypeId != "SequesterPlant") throw new System.Exception("locked blocks self-check failed: " + allInv.Count + " of 4 blocks are sorted, expected only the Sequester Plant");
            allInv.Clear(); scanBlocks.Clear(); scanPos = scanPhase = 0;
            // election self-check: priority= in a PB's Custom Data beats station-over-ship and the id order (NotResponding)
            var gStation = Fake.Make<IMyCubeGrid>("IsStatic", true); var gShip = Fake.Make<IMyCubeGrid>("IsStatic", false);
            System.Func<string, IMyCubeGrid, long, IMyTerminalBlock> pbOf = (cd, g, id) => Fake.Make<IMyProgrammableBlock>("CustomData", cd, "CubeGrid", g, "EntityId", id);
            var pStation = pbOf("[DUTC-INV-ACTIVE:4]\n", gStation, 5);
            var pShipHi = pbOf("[DUTC-INV-ACTIVE:9]\r\n  Priority = 2\r\n", gShip, 1);
            var pShip = pbOf("", gShip, 2);
            var pStationLow = pbOf("priority=-1", gStation, 3);
            if (!Wins(pShipHi, pStation) || Wins(pStation, pShipHi) || !Wins(pStation, pShip) || Wins(pShip, pStation)
                || !Wins(pShipHi, pShip) || !Wins(pShip, pStationLow) || Wins(pStationLow, pShip)) throw new System.Exception("election self-check failed");
            // heartbeat self-check: a PB stays alive for a minute without a new beat, however slow its passes
            beatSeen.Clear(); beatTime.Clear();
            bool a1 = Alive(7, "5"), a2 = Alive(7, "5");
            beatTime[7] = System.DateTime.UtcNow.AddSeconds(-61);
            bool a3 = Alive(7, "5"), a4 = Alive(7, "6");
            if (!a1 || !a2 || a3 || !a4) throw new System.Exception("heartbeat self-check failed");
            beatSeen.Clear(); beatTime.Clear();
            // refinery self-check: Industrial Overhaul's Incinerator takes iron ore AND components, it must never be fed (BanzaiBlitz)
            var refAcc = new Dictionary<string, MyItemType[]> {
                { "Incinerator", new[] { MyItemType.MakeOre("Iron"), MyItemType.MakeOre("Stone"), MyItemType.MakeComponent("SteelPlate") } },
                { "Blast Furnace", new[] { MyItemType.MakeOre("Iron"), MyItemType.MakeOre("CrushedIron") } } };
            foreach (var kv in refAcc)
            {
                var acc = kv.Value;
                var rinv0 = Fake.MakeWith<IMyInventory>((n, a) => {
                    if (n != "GetAcceptedItems") return null;
                    var f = a[1] as System.Func<MyItemType, bool>;
                    foreach (var t in acc) if (f == null || f(t)) ((List<MyItemType>)a[0]).Add(t);
                    return Fake.Handled; });
                var rf = Fake.MakeWith<IMyRefinery>((n, a) => n == "GetInventory" ? rinv0 : null, "BlockDefinition", new VRage.ObjectBuilders.SerializableDefinitionId(default(VRage.ObjectBuilders.MyObjectBuilderType), "Ref_" + kv.Key));
                if (OreRefinery(rf) != (kv.Key == "Blast Furnace")) throw new System.Exception("refinery self-check failed on " + kv.Key);
            }
            // eviction self-check: crushed iron (not on the ore list) stays in the furnace while stone waits in cargo
            var moves = new List<string>();
            IMyInventory furnInv = null;
            var furnItems = new[] { new MyInventoryItem(MyItemType.MakeOre("Stone"), 1, (MyFixedPoint)500), new MyInventoryItem(MyItemType.MakeOre("CrushedIron"), 2, (MyFixedPoint)500) };
            furnInv = Fake.MakeWith<IMyInventory>((n, a) => {
                if (n == "GetItems") { ((List<MyInventoryItem>)a[0]).AddRange(furnItems); return Fake.Handled; }
                if (n == "TransferItemTo") { if (a[0] != furnInv) moves.Add("evict " + furnItems[(int)a[1]].Type.SubtypeId); return true; }
                return null; }, "CurrentVolume", (MyFixedPoint)0.5f, "MaxVolume", (MyFixedPoint)1f);
            var oreBox = Fake.MakeWith<IMyTerminalBlock>((n, a) => n == "GetInventory" ? Fake.MakeWith<IMyInventory>((n2, x2) =>
                n2 == "GetItemAmount" ? (object)(MyFixedPoint)(((MyItemType)x2[0]).SubtypeId == "Stone" ? 500 : 0) : n2 == "CanItemsBeAdded" ? (object)true : null,
                "CurrentVolume", (MyFixedPoint)0f, "MaxVolume", (MyFixedPoint)10f) : null, "CustomName", "Ores");
            for (int c = 0; c < NCAT; c++) cats[c].Clear();
            cats[ORE].Add(oreBox);
            refineries = new List<IMyRefinery> { Fake.MakeWith<IMyRefinery>((n, a) => n == "GetInventory" ? furnInv : null) };
            Refine();
            if (moves.Count > 0) throw new System.Exception("eviction self-check failed: " + string.Join(", ", moves));
            // Special template self-check: never written over the player's own lines
            var spc = Fake.Make<IMyTerminalBlock>("CustomData", "SteelPlate=500");
            var spcNew = Fake.Make<IMyTerminalBlock>("CustomData", "");
            EnsureSpecialTemplate(spc); EnsureSpecialTemplate(spcNew);
            if (spc.CustomData != "SteelPlate=500" || !spcNew.CustomData.Contains("DUTC Special")) throw new System.Exception("Special template self-check failed");
            // autocrafting setup self-check: with the marker line deleted, the player's quota keeps winning
            var craftP = Fake.MakeWith<IMyTextPanel>((n, a) => n == "GetText" ? "" : null, "CustomData", "SteelPlate=5000\n-Motor=0", "CustomName", "LCD Autocrafting");
            bpCache.Clear(); noBp.Clear();
            SetupCraftCD(craftP);
            bpCache.Clear(); actions.Clear();
            if (craftP.CustomData.Contains("SteelPlate=0") || craftP.CustomData.Contains("\nMotor=0") || !craftP.CustomData.Contains("SteelPlate=5000"))
                throw new System.Exception("autocrafting setup self-check failed:\n" + craftP.CustomData);
            double[] fills = { 0.342, 0.618, 0.784, 0.121, 0.086, 0.229, 0.45 };
            int[] counts = { 2, 2, 3, 1, 1, 1, 1 };
            for (int c = 0; c < NCAT; c++) { cats[c].Clear(); if (c < fills.Length) for (int i = 0; i < counts[c]; i++) cats[c].Add(Cargo(fills[c])); }
            refineries = N<IMyRefinery>(4); assemblers = N<IMyAssembler>(6); gens = N<IMyGasGenerator>(4);
            irrig = N<IMyGasGenerator>(0); reactors = N<IMyReactor>(2); tanks = N<IMyGasTank>(6);
            specials = N<IMyTerminalBlock>(1); guns = N<IMyUserControllableGun>(8);
            queued.Clear(); queued[Id("SteelPlate")] = 410; queued[Id("Motor")] = 2;
            warnings.Clear();
            warnings.Add("Cargo 7 is 96% full - add storage or empty it");
            warnings.Add("No blueprint found for SabiroidPlushie - add it to Custom Data as ignored");
            warnings.Add("No conveyor-connected cargo container free to assign for 'Components'!");
            warnings.Add("No conveyor path: 'Large Refinery 2' -> 'Large Cargo Container Components 4'");
            actions.Clear();
            actions.AddRange(new[] { "14:02:11 Queued 410 SteelPlate", "14:02:09 Ice: Miner Dock -> O2/H2 Gen 2", "14:01:58 SteelPlate: Connector -> Components",
                "14:01:44 Assigned 'Cargo 4' for Ores", "14:01:30 Cleaned up Assembler 3", "14:01:12 Uranium: Cargo 2 -> Large Reactor",
                "14:00:57 Filled 3 bottles at H2 Tank 4", "14:00:41 Iron: Refinery 2 balanced with Refinery 3", "14:00:20 Loaded 40 NATO into Gatling Turret 5" });

            switch (screen)
            {
                case "main": DrawMain(s, 1f); break;
                case "warn": DrawList(s, "WARNINGS", WarnRows(), true, 1f); break;
                case "act": DrawList(s, "ACTIONS", ActRows(), true, 1f); break;
                case "inv": DrawList(s, "ITEM STOCK", StockRows(), true, 1f); break;
                case "chain":
                {
                    // "Stock DUTC-inv" holds 30 echo rows, "Stock DUTC-inv 2" has empty Custom
                    // Data and continues the list - this preview is the SECOND screen
                    var junk = new List<VRage.Game.GUI.TextPanel.MySprite>();
                    var lead = Panel("Stock DUTC-inv", Rows30(), 1L, s, (n, a) => n == "DrawFrame" ? (object)new VRage.Game.GUI.TextPanel.MySpriteDrawFrame(fr => { junk.Clear(); fr.AddToList(junk); }) : null);
                    var next = Panel("Stock DUTC-inv 2", "", 2L, s, (n, a) => n == "DrawFrame" ? (object)s.DrawFrame() : null);
                    invHolders.Clear(); invHolders.Add(next); invHolders.Add(lead);
                    InvChains();
                    WriteInv(lead);
                    break;
                }
                case "craft":
                    craftLCDs.Clear(); craftLCDs.Add(Fake.Make<IMyTextPanel>("CustomName", "LCD Autocrafting"));
                    CraftRows();
                    DrawCraftPanel(s, 0, 0, true, 1f);
                    break;
            }
        }

        static IMyTextPanel Panel(string name, string cd, long id, IMyTextSurface like, System.Func<string, object[], object> onCall)
        {
            return Fake.MakeWith<IMyTextPanel>(onCall, "CustomName", name, "CustomData", cd, "EntityId", id,
                "SurfaceSize", like.SurfaceSize, "TextureSize", like.TextureSize, "ContentType", VRage.Game.GUI.TextPanel.ContentType.SCRIPT);
        }
        static string Rows30() { var sb = new System.Text.StringBuilder(); for (int k = 1; k <= 30; k++) sb.Append("echo Row ").Append(k).Append('\n'); return sb.ToString(); }

        // the rows RenderInv builds for "Component" + "Ingot" filters
        List<UiRow> StockRows()
        {
            var r = new List<UiRow>();
            r.Add(new UiRow { kind = 0, name = "COMPONENT", col = UI_DIM });
            string[] cn = { "SteelPlate", "Construction", "SmallTube", "InteriorPlate", "Motor", "Computer", "MetalGrid", "Girder" };
            double[] cv = { 15200, 5100, 3000, 2500, 1500, 1480, 1200, 812 };
            foreach (var i in new[] { 0, 1, 2, 3, 4, 5, 6, 7 })
                r.Add(new UiRow { kind = 1, name = cn[i] + " (Co)", val = Num(cv[i]), frac = cv[i] / cv[0], col = catColors[COMP] });
            r.Add(new UiRow { kind = 0, name = "INGOT", col = UI_DIM });
            string[] iname = { "Iron", "Gravel", "Nickel", "Silicon", "Cobalt", "Uranium" };
            double[] iv = { 84100, 31500, 12200, 9800, 3400, 512 };
            string[] ore = { " +12k", "", " +2.1k", "", " +840", "" };
            for (int i = 0; i < iname.Length; i++)
                r.Add(new UiRow { kind = 1, name = iname[i] + " (In)", val = Num(iv[i]) + ore[i], frac = iv[i] / iv[0], col = catColors[INGOT] });
            return r;
        }

        void CraftRows()
        {
            craftRows.Clear();
            object[][] d = {
                new object[] { "BulletproofGlass", 512.0, 500.0, 0, 0.0 }, new object[] { "Computer", 1500.0, 1500.0, 0, 0.0 },
                new object[] { "Construction", 4200.0, 5000.0, 0, 820.0 }, new object[] { "Detector", 61.0, 60.0, 0, 0.0 },
                new object[] { "Explosives", 12.0, 30.0, 0, 0.0 }, new object[] { "GravityGenerator", 15.0, 15.0, 0, 0.0 },
                new object[] { "InteriorPlate", 4000.0, 4000.0, 0, 0.0 }, new object[] { "MediumCalibreAmmo", 100.0, 200.0, -3, 0.0 },
                new object[] { "MetalGrid", 1200.0, 1200.0, 0, 0.0 }, new object[] { "Motor", 980.0, 1500.0, 0, 520.0 },
                new object[] { "SabiroidPlushie", 1.0, 5.0, -1, 0.0 }, new object[] { "SteelPlate", 15400.0, 15000.0, 0, 0.0 },
                new object[] { "Thrust", 302.0, 400.0, 0, 98.0 } };
            foreach (var x in d)
                craftRows.Add(new CRow { name = (string)x[0], cur = (double)x[1], want = (double)x[2], state = (int)x[3], inQ = (double)x[4] });
        }
    }
}
