// ---------- MODULE: shared helpers ----------

int SrcInvIndex(IMyTerminalBlock b) { return b is IMyProductionBlock ? 1 : 0; }

// classification is cached per item type - the food word scan only ever runs once per type
Dictionary<MyItemType,int> catCache = new Dictionary<MyItemType,int>();
int Cat(MyItemType t)
{
    int c;
    if (catCache.TryGetValue(t, out c)) return c;
    c = CatCalc(t);
    catCache[t] = c;
    return c;
}

int CatCalc(MyItemType t)
{
    foreach (var s in foodItems) if (t.SubtypeId == s) return FOOD;
    string ty = t.TypeId;
    // ice only becomes its own category when an "Ice" container exists -
    // otherwise it stays an Ore, exactly like before
    if (ty.EndsWith("_Ore")) return hadIce && IsIce(t) ? ICE : ORE;
    // same for gravel and a "Gravel" container (thanks EBALL360)
    if (ty.EndsWith("_Ingot")) return hadGravel && t.SubtypeId == "Stone" ? GRAVEL : INGOT;
    if (ty.EndsWith("_Component")) return COMP;
    if (ty.EndsWith("_AmmoMagazine")) return AMMO;
    if (ty.EndsWith("_OxygenContainerObject") || ty.EndsWith("_GasContainerObject")) return BOTTLE;
    // broad type match: catches modded builder types like FoodItem, EdibleItem,
    // DrinkItem, SeedPack... not just the exact vanilla suffixes
    if (ty.Contains("Consumable") || ty.Contains("Ingredient") || ty.Contains("Seed") || ty.Contains("Food") || ty.Contains("Edible") || ty.Contains("Drink")) return FOOD;
    // vegetables and other produce that mods ship under a generic item type:
    // match by name, AFTER every real category had its chance (thanks Lord Byte)
    foreach (var w in foodWords) if (t.SubtypeId.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return FOOD;
    if (ty.EndsWith("_PhysicalGunObject") || ty.EndsWith("_PhysicalObject") || ty.EndsWith("_Datapad")) return TOOL;
    return -1;
}

bool IsCat(IMyTerminalBlock b, int c) { return cats[c].Contains(b); }

// fill order from a container name, Isy's tags: [P1] before [P2], [PMax] first, [PMin] last,
// no tag after the numbered ones. P:1 works too (thanks Lanski)
int OrderTag(string n)
{
    var m = System.Text.RegularExpressions.Regex.Match(n, @"(?i)(?:\[P:?|\bP:)(\d{1,6}|max|min)\b");
    if (!m.Success) return int.MaxValue - 1;
    string v = m.Groups[1].Value.ToLower();
    return v == "max" ? -1 : v == "min" ? int.MaxValue : int.Parse(v);
}
int Order(IMyTerminalBlock b) { int o; return fillOrder.TryGetValue(b.EntityId, out o) ? o : int.MaxValue - 1; }

// panel order for multi-screen autocrafting: the number after the keyword,
// 0 when unnumbered, so "Autocrafting" leads and "Autocrafting 2" follows
int CraftOrd(string n)
{
    int p = n.IndexOf(CRAFT_KEY);
    if (p < 0) return int.MaxValue;
    var m = System.Text.RegularExpressions.Regex.Match(n.Substring(p + CRAFT_KEY.Length), @"\d+");
    return m.Success ? int.Parse(m.Value) : 0;
}

// any ice-type ore, modded included: FilteredIce, AlienLakeIce... (thanks aantono)
bool IsIce(MyItemType t) { return t.TypeId.EndsWith("_Ore") && t.SubtypeId.IndexOf("Ice", StringComparison.OrdinalIgnoreCase) >= 0; }

bool MatchList(IMyTerminalBlock b, string[] list)
{
    foreach (var s in list)
    {
        if (s == null || s == "") continue;
        if (b.CustomName.Contains(s) || b.BlockDefinition.SubtypeId.Contains(s)) return true;
    }
    return false;
}

bool HasSpace(IMyInventory inv) { return (double)inv.CurrentVolume < (double)inv.MaxVolume * 0.98; }

// conveyor path checks are ENGINE pathfinding - expensive on huge grids and not
// counted by the instruction limit. Results are cached and refreshed every ~5 min.
bool CanMove(IMyInventory src, long srcId, IMyInventory dst, long dstId, MyItemType t)
{
    long key = srcId * 397 ^ dstId;
    bool ok;
    // a "yes" holds for the pair, a "no" only for that item: small conveyor tubes pass ore and
    // small parts but not steel plates, and one refused plate used to block everything else
    if (convCache.TryGetValue(key, out ok) && ok) return true;
    long no = key * 31 + t.GetHashCode();
    if (convCache.TryGetValue(no, out ok)) return ok;
    try { ok = src.CanTransferItemTo(dst, t); } catch { ok = false; }
    convCache[ok ? key : no] = ok;
    return ok;
}

// conveyor path checks and big transfers run inside the game and don't count
// toward the instruction limit - a 1400-inventory base ran past the time limit
// in one run (thanks EBALL360). Loops stop here and carry on next run.
bool Late() { return (DateTime.UtcNow - runStart).TotalMilliseconds > runBudgetMs; }

// can this block's inventory reach this PB's home network (picked in Scan)?
// cached + budgeted: a few live probes per run, rest deferred
bool Reachable(IMyTerminalBlock b)
{
    bool v;
    if (reachCache.TryGetValue(b.EntityId, out v)) return v;
    if (reachBudget <= 0 || Late()) return false;
    reachBudget--;
    if (home == null || home == b || home.Closed) v = true;
    else try { v = b.GetInventory(0).IsConnectedTo(home.GetInventory(0)); } catch { v = true; }
    reachCache[b.EntityId] = v;
    return v;
}

// false only for blocks KNOWN to sit on another conveyor network
bool Island(IMyTerminalBlock b) { bool v; return !reachCache.TryGetValue(b.EntityId, out v) || v; }

// who "unload" / "load" trade with: a station, or the grid docked straight to this one. Another
// ship on the same base is neither - pod A's cargo used to end up in pod B (thanks EBALL360)
bool Mate(IMyTerminalBlock b)
{
    if (b.CubeGrid.IsStatic) return true;
    foreach (var g in mates) if (b.CubeGrid.IsSameConstructAs(g)) return true;
    return false;
}

// does another running instance share our conveyor network? Grids attached
// without one (space elevator tether...) each keep their own active manager
// instead of one standing by for a manager that can't reach it (thanks EBALL360)
bool Linked(IMyProgrammableBlock p)
{
    IMyTerminalBlock any = null;
    foreach (var b in allInv)
    {
        if (b.CubeGrid != p.CubeGrid) continue;
        if (b is IMyProductionBlock || b is IMyShipConnector) { any = b; break; }
        if (any == null) any = b;
    }
    if (any == null) return true;
    Reachable(any);
    return Island(any);
}

// with an item type, containers whose inventory refuses it are skipped -
// single-item modded boxes (gravel-only, ingot-only...) (thanks EBALL360)
IMyTerminalBlock DestFor(int c, IMyTerminalBlock exclude, MyItemType? t = null)
{
    foreach (var w in cats[c])
    {
        if (w == exclude || !Island(w)) continue;
        var inv = w.GetInventory(0);
        if (HasSpace(inv) && (t == null || Fits(inv, t.Value))) return w;
    }
    return null;
}

bool Fits(IMyInventory inv, MyItemType t)
{
    try { return inv.CanItemsBeAdded(1, t); } catch { return true; }
}

// item types an inventory takes, read from its whitelist (free space doesn't matter);
// -1 if the game can't say
int Accepts(IMyInventory inv, Func<MyItemType,bool> f = null)
{
    var l = new List<MyItemType>();
    try { inv.GetAcceptedItems(l, f); } catch { return -1; }
    return l.Count;
}

// what a reactor burns, read from what its inventory accepts:
// 0 = uranium, 1 = ice (Helios fusion etc.), 2 = some other modded fuel
Dictionary<string,int> fuelKind = new Dictionary<string,int>();
int ReactorFuel(IMyReactor r)
{
    string k = r.BlockDefinition.ToString();
    int f;
    if (fuelKind.TryGetValue(k, out f)) return f;
    var inv = r.GetInventory(0);
    // a reactor taking several fuels stocks itself (TD Dual-Fuel Power Core pulls
    // deuterium + uranium to its own Keep sliders): the uranium cap switched its pull
    // off, so it never got deuterium and ran at 60% (thanks EBALL360)
    if (Accepts(inv) > 1) { fuelKind[k] = 2; return 2; }
    var ur = MyItemType.MakeIngot("Uranium");
    var ice = MyItemType.MakeOre("Ice");
    // amount check first - a reactor filled to the brim refuses even its own fuel
    if ((double)inv.GetItemAmount(ur) > 0 || Fits(inv, ur)) f = 0;
    else if ((double)inv.GetItemAmount(ice) > 0 || Fits(inv, ice)) f = 1;
    else return 2;   // not cached, checked again next scan
    fuelKind[k] = f;
    return f;
}

// a gas generator taking more than ice and bottles (Life'Tech deuterium processors
// burn stone, gravel and deuterium ore) feeds itself: ice balancing switched its pull
// off and sorting took its stone back out (thanks Commander Wolf)
bool IceGen(IMyTerminalBlock g)
{
    string k = g.BlockDefinition.ToString();
    int f;
    if (!fuelKind.TryGetValue(k, out f))
        fuelKind[k] = f = Accepts(g.GetInventory(0), t => !IsIce(t) && !t.TypeId.EndsWith("ContainerObject")) > 0 ? 2 : 1;
    return f == 1;
}

// does PB a beat PB b in the multi-instance election? A priority=N line in its Custom
// Data wins first, highest number, no line counts as 0 (thanks NotResponding).
// Then station beats ship, then lowest EntityId
bool Wins(IMyTerminalBlock a, IMyTerminalBlock b)
{
    int pa = Prio(a), pb = Prio(b);
    if (pa != pb) return pa > pb;
    if (a.CubeGrid.IsStatic != b.CubeGrid.IsStatic) return a.CubeGrid.IsStatic;
    return a.EntityId < b.EntityId;
}

// is the PB behind this heartbeat still running the script? Measured in time, not in our
// own passes: a ship finishes five passes before a big base finishes one, took the base
// for dead and ran as a second manager next to it.
// shortcut: a base whose one pass takes over a minute still looks dead, raise the 60 then
bool Alive(long id, string beat)
{
    string last;
    if (!beatSeen.TryGetValue(id, out last) || last != beat) { beatSeen[id] = beat; beatTime[id] = DateTime.UtcNow; return true; }
    return (DateTime.UtcNow - beatTime[id]).TotalSeconds < 60;
}

int Prio(IMyTerminalBlock b)
{
    var m = System.Text.RegularExpressions.Regex.Match(b.CustomData, @"(?im)^\s*priority\s*=\s*(-?\d+)");
    int n;
    return m.Success && int.TryParse(m.Groups[1].Value, out n) ? n : 0;
}

// refineries that can't take iron ore (Deuterium Processor and other special mods) run on
// their own conveyor pull: feeding them by ore priority stuffed them with Stone (thanks EBALL360)
Dictionary<string,bool> oreRef = new Dictionary<string,bool>();
bool OreRefinery(IMyTerminalBlock b)
{
    string k = b.BlockDefinition.ToString();
    bool v;
    if (oreRef.TryGetValue(k, out v)) return v;
    // a block that also takes components is a disposal, not a refinery: Industrial
    // Overhaul's Incinerator takes iron ore too and was fed ore to destroy (thanks BanzaiBlitz)
    var inv = b.GetInventory(0);
    v = Accepts(inv, t => t.SubtypeId == "Iron" && t.TypeId.EndsWith("_Ore")) != 0 && Accepts(inv, t => t.TypeId.EndsWith("_Component")) <= 0;
    oreRef[k] = v;
    return v;
}

// one vanilla item per category: auto-assign only tags a box that can hold it.
// Filled at the END of the constructor, not as a field initializer: MyItemType
// needs the game's type table, and outside the game (pbcheck preview tool) a
// throwing field initializer skips the whole constructor, leaving cats[] null.
MyItemType[] catProbe;
void InitProbes()
{
    catProbe = new MyItemType[] {
    MyItemType.MakeOre("Iron"), MyItemType.MakeIngot("Iron"), MyItemType.MakeComponent("SteelPlate"),
    MyItemType.MakeTool("WelderItem"), MyItemType.MakeAmmo("NATO_25x184mm"),
    new MyItemType("MyObjectBuilder_OxygenContainerObject", "OxygenBottle"),
    new MyItemType("MyObjectBuilder_ConsumableItem", "ClangCola"),
    MyItemType.MakeOre("Ice"), MyItemType.MakeIngot("Stone") };
}

bool Tankable(MyItemType t)
{
    foreach (var s in tankableBottles) if (t.SubtypeId == s) return true;
    return false;
}

IMyGasTank FindTank(MyItemType t)
{
    foreach (var tk in tanks)
    {
        if (tk.FilledRatio < 0.01) continue;
        // only a tank that takes the bottle can fill it: the old name check sent oxygen
        // bottles to Life'Tech deuterium tanks, which take none (thanks Commander Wolf)
        var inv = tk.GetInventory(0);
        if ((double)inv.MaxVolume - (double)inv.CurrentVolume < 0.13 || !Fits(inv, t)) continue;
        tk.AutoRefillBottles = true;
        return tk;
    }
    return null;
}

double PullTo(IMyInventory dst, MyItemType t, double amount, IMyTerminalBlock exclude)
{
    double before = (double)dst.GetItemAmount(t);
    double got = 0;
    long dstId = dst.Owner != null ? dst.Owner.EntityId : 0;
    int c = Cat(t);
    var items = new List<MyInventoryItem>();
    for (int pass = 0; pass < 2; pass++)
    {
        var list = (pass == 0 && c >= 0) ? cats[c] : allInv;
        foreach (var b in list)
        {
            if (Runtime.CurrentInstructionCount > 42000 || Late()) return got;
            if (b == exclude || !Island(b)) continue;
            if (pass == 1 && c >= 0 && IsCat(b, c)) continue;
            if (b is IMyReactor) continue;
            if (b is IMyGasGenerator && (IsIce(t) || !IceGen(b))) continue;
            if (b is IMyUserControllableGun) continue;
            if (b is IMyShipWelder && (excludeWelders || IsBaR(b))) continue;
            if (excludeGrinders && b is IMyShipGrinder) continue;
            if (excludeDrills && b is IMyShipDrill) continue;
            if (b.CustomName.Contains(HIDDEN_KEY)) continue;
            if (c >= 0 && shipMode != 2 && !b.IsSameConstructAs(Me) && b.CustomName.Contains(catKeys[c])) continue;
            if (shipMode == 2 && !b.IsSameConstructAs(Me) && !Mate(b)) continue;
            var inv = b.GetInventory(SrcInvIndex(b));
            if ((double)inv.GetItemAmount(t) <= 0) continue;
            if (!CanMove(inv, b.EntityId, dst, dstId, t)) continue;
            items.Clear(); inv.GetItems(items);
            for (int i = items.Count - 1; i >= 0; i--)
            {
                if (!items[i].Type.Equals(t)) continue;
                double take = Math.Min(amount - got, (double)items[i].Amount);
                if (take <= 0) break;
                inv.TransferItemTo(dst, i, null, true, (VRage.MyFixedPoint)take);
                got = (double)dst.GetItemAmount(t) - before;
                if (got >= amount - 0.01) return got;
                if (((double)dst.MaxVolume - (double)dst.CurrentVolume) * 1000.0 < 5) return got;
            }
        }
        if (c < 0) break;
    }
    return got;
}

double PushFrom(IMyInventory src, MyItemType t, double amount, IMyInventory dst)
{
    double before = (double)dst.GetItemAmount(t);
    double done = 0;
    var items = new List<MyInventoryItem>();
    src.GetItems(items);
    for (int i = items.Count - 1; i >= 0; i--)
    {
        if (!items[i].Type.Equals(t)) continue;
        double take = Math.Min(amount - done, (double)items[i].Amount);
        if (take <= 0) break;
        src.TransferItemTo(dst, i, null, true, (VRage.MyFixedPoint)take);
        done = (double)dst.GetItemAmount(t) - before;
        if (done >= amount - 0.01) break;
    }
    return done;
}

double CountOf(MyItemType t) { double v; stock.TryGetValue(t, out v); return v; }
// what autocraft quotas see (docked ships / turrets / specials filtered per config)
double CountOfCraft(MyItemType t) { double v; craftStock.TryGetValue(t, out v); return v; }

// Nanobot Build & Repair blocks manage their own inventory - never touch them
Dictionary<long,bool> barCache = new Dictionary<long,bool>();
bool IsBaR(IMyTerminalBlock b)
{
    bool v;
    if (barCache.TryGetValue(b.EntityId, out v)) return v;
    v = false;
    try { b.GetValueBool("BuildAndRepair.ScriptControlled"); v = true; } catch { }
    barCache[b.EntityId] = v;
    return v;
}

void EnsureSpecialTemplate(IMyTerminalBlock b)
{
    // empty Custom Data only: on top of the player's own lines its SteelPlate=0 pushed their
    // plates out and their SteelPlate=500 pulled them back, every pass
    if (b.CustomData.Trim().Length > 0) return;
    b.CustomData = "# DUTC Special Container\n# One line per item: Name=Amount\n# Modes (IIM compatible):\n#   Name=100   keep 100, remove excess\n#   Name=100M  keep at least 100, ignore excess\n#   Name=100L  never fill, only remove above 100\n#   Name=All   store everything it can get\n#   Others=0   send everything not listed here to storage\n# Ambiguous names: prefix the type, e.g. Ore/Stone=100\nSteelPlate=0\n" + b.CustomData;
}

void Warn(string m) { if (warnSet.Add(m)) warnings.Add(m); }

void Act(string m)
{
    actions.Insert(0, DateTime.Now.ToString("HH:mm:ss") + " " + m);
    if (actions.Count > 25) actions.RemoveAt(25);
}

string StripPct(string n)
{
    return System.Text.RegularExpressions.Regex.Replace(n, @"\s*\(\d+\.?\d*%\)", "");
}

string Pct(double cur, double max)
{
    if (max <= 0) return "0%";
    return Math.Round(cur / max * 100, 1) + "%";
}

string Num(double v)
{
    if (v >= 1000000) return Math.Round(v / 1000000, 1) + "M";
    if (v >= 10000) return Math.Round(v / 1000, 1) + "k";
    return Math.Round(v).ToString();
}
