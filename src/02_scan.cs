// ---------- MODULE: block scanning + item counting + container assignment ----------

// big bases: block processing is chunked across ticks so one scan can never
// stall the game (thanks Oxnard for the 1044-inventory report)
// three phases, none of which can overrun on a huge grid (thanks EBALL360 -
// Space Nova proved the one-tick setup and finish parts were the real bombs):
//   0 = election + clears + an engine-side block grab with NO per-block lambda
//   1 = chunked per-block pass (inventory logic AND screen tag detection)
//   2 = finish: dedup, sorts with precomputed keys
bool Scan()
{
    if (scanPhase == 0)
    {
        cycles++;
        fresh = true;
        warnings.Clear(); warnSet.Clear();
        // conveyor path results are cached; refresh them every ~5 minutes
        if (cycles % 150 == 0) { convCache.Clear(); reachCache.Clear(); }

        // multi-instance election: mark this PB, then check for other running instances.
        // Highest priority= wins, then station beats ship, then lowest EntityId (see Wins). Loser goes standby.
        // The marker carries a HEARTBEAT number that ticks while the script runs - a
        // leftover marker on a PB that is not actually running the script stops
        // ticking and gets ignored, so it can never lock a live instance into
        // standby with a blank autocrafting screen (thanks Enig)
        string myMark = "[DUTC-INV-ACTIVE:" + (cycles % 100000) + "]";
        var mym = System.Text.RegularExpressions.Regex.Match(Me.CustomData, @"\[DUTC-INV-ACTIVE:?\d*\]");
        if (mym.Success) Me.CustomData = Me.CustomData.Replace(mym.Value, myMark);
        else Me.CustomData = myMark + "\n" + Me.CustomData;
        standby = false; masterName = "";
        otherGrids.Clear();
        var pbs = new List<IMyProgrammableBlock>();
        GridTerminalSystem.GetBlocksOfType(pbs, p => p != Me && p.IsWorking && p.CustomData.Contains("[DUTC-INV-ACTIVE"));
        foreach (var p in pbs)
        {
            var om = System.Text.RegularExpressions.Regex.Match(p.CustomData, @"\[DUTC-INV-ACTIVE:?(\d*)\]");
            string beat = om.Success ? om.Groups[1].Value : "?";
            if (!Alive(p.EntityId, beat)) continue;
            // an instance on another conveyor network runs that network - it can't
            // take over ours, and its own grid's screens are left to it
            if (!Linked(p)) { otherGrids.Add(p.CubeGrid); continue; }
            if (Wins(p, Me) && !standby)
            {
                standby = true;
                masterName = p.CustomName + " on '" + p.CubeGrid.CustomName + "'";
            }
        }
        for (int i = 0; i < NCAT; i++) cats[i].Clear();
        allInv.Clear(); specials.Clear(); untagged.Clear();
        refineries.Clear(); assemblers.Clear(); manualAsm.Clear(); gens.Clear(); irrig.Clear(); reactors.Clear(); dockReac.Clear(); iceReac.Clear(); tanks.Clear(); guns.Clear();
        noSortGrids.Clear(); mates.Clear();
        mainHolders.Clear(); invHolders.Clear(); warnHolders.Clear(); actHolders.Clear();
        var conns = new List<IMyShipConnector>();
        GridTerminalSystem.GetBlocksOfType(conns);
        foreach (var c in conns)
        {
            if (c.Status != MyShipConnectorStatus.Connected) continue;
            var o = c.OtherConnector; if (o == null) continue;
            bool ours = c.CubeGrid.IsSameConstructAs(Me.CubeGrid);
            if (ours) mates.Add(o.CubeGrid);
            if (!c.CustomName.Contains(NO_SORT_CONNECTOR) && !c.CustomName.Contains(NO_IIM_CONNECTOR)) continue;
            noSortGrids.Add(ours ? o.CubeGrid : c.CubeGrid);
        }
        // no predicate lambda: on a 10k+ block grid a per-block lambda alone can
        // blow the 50k limit in this single tick - filtering happens chunked below
        GridTerminalSystem.GetBlocks(scanBlocks);
        scanPos = 0;
        scanPhase = 1;
        return false;
    }
    if (scanPhase == 1)
    {
    int processed = 0;
    for (; scanPos < scanBlocks.Count; scanPos++)
    {
        if (processed >= scanChunk || Runtime.CurrentInstructionCount > 30000) return false;
        var b = scanBlocks[scanPos];
        bool same = b.IsSameConstructAs(Me);
        if (same && !otherGrids.Contains(b.CubeGrid))
        {
            if (HasTag(b, MAIN_TAGS)) mainHolders.Add(b);
            if (HasTag(b, INV_TAGS)) invHolders.Add(b);
            if (HasTag(b, WARN_TAGS)) warnHolders.Add(b);
            if (HasTag(b, ACT_TAGS)) actHolders.Add(b);
        }
        if (!b.HasInventory) continue;
        processed++;
        string n = b.CustomName;
        if (!same)
        {
            if (!includeDockedGrids) continue;
            bool skip = false;
            foreach (var g in noSortGrids) if (b.CubeGrid.IsSameConstructAs(g)) { skip = true; break; }
            if (skip) continue;
        }
        bool locked = MatchList(b, lockedBlocks);
        foreach (var k in lockedKeywords) if (n.Contains(k)) { locked = true; break; }
        if (locked) continue;
        string def = b.BlockDefinition.TypeIdString;
        if (def.Contains("Parachute") || def.Contains("VendingMachine") || def.Contains("StoreBlock")) continue;
        bool manual = n.Contains(MANUAL_KEY);
        if (n.Contains(SPECIAL_KEY)) { specials.Add(b); EnsureSpecialTemplate(b); continue; }
        allInv.Add(b);
        // blocks known to be on another conveyor network still count as stock but
        // are never type containers or machines of ours (thanks EBALL360)
        same = same && Island(b);
        bool tagged = false;
        // machines can't be type containers - a "Food Processor" contains the word
        // Food but must never be treated as the Food storage (thanks Oxnard)
        bool storageBlock = !(b is IMyProductionBlock) && !(b is IMyReactor) && !(b is IMyGasGenerator) && !(b is IMyGasTank);
        bool storBlack = MatchList(b, storageBlacklist);
        if (same && storageBlock && !storBlack)
            for (int c = 0; c < NCAT; c++)
                if (n.Contains(catKeys[c])) { cats[c].Add(b); tagged = true; }
        if (b is IMyRefinery) { if (!manual && same && b.IsWorking && OreRefinery(b)) refineries.Add((IMyRefinery)b); }
        else if (b is IMyAssembler) { if (same && b.IsWorking) (manual ? manualAsm : assemblers).Add((IMyAssembler)b); }
        else if (b is IMyGasGenerator)
        {
            var g = (IMyGasGenerator)b;
            if (!manual && same && b.IsFunctional && g.Enabled)
            {
                if (!IceGen(b)) g.UseConveyorSystem = true;
                else (MatchList(b, irrigationBlocks) ? irrig : gens).Add(g);
            }
        }
        else if (b is IMyReactor)
        {
            if (!manual && same && b.IsFunctional && ((IMyFunctionalBlock)b).Enabled)
            {
                // only uranium reactors get the uranium treatment - it switched the
                // conveyor pull off on ice reactors too and starved them (thanks EBALL360).
                // Other modded fuels aren't managed and keep their own pull
                var r = (IMyReactor)b;
                int k = ReactorFuel(r);
                if (k == 0) reactors.Add(r); else if (k == 1) iceReac.Add(r); else r.UseConveyorSystem = true;
            }
            // a parked drone often has its reactor switched off, so only IsFunctional here
            else if (uraniumDocked && !manual && !b.IsSameConstructAs(Me) && b.IsFunctional && Island(b)
                     && ReactorFuel((IMyReactor)b) == 0) dockReac.Add((IMyReactor)b);
        }
        else if (b is IMyGasTank) { if (!manual && same && b.IsWorking) tanks.Add((IMyGasTank)b); }
        else if (b is IMyUserControllableGun) { if (!manual && b.IsFunctional && Island(b)) guns.Add((IMyUserControllableGun)b); }
        else if (b is IMyCargoContainer && same && !tagged && !storBlack && !n.Contains(HIDDEN_KEY)
                 && (storageWhitelist.Length == 0 || MatchList(b, storageWhitelist))) untagged.Add((IMyCargoContainer)b);
    }
    scanPos = 0;
    scanPhase = 2;
    return false;
    }
    scanPhase = 0;
    // the moment Ice containers appear (or all vanish) the cached item
    // classification is stale - ice flips between Ore and Ice category
    if ((cats[ICE].Count > 0) != hadIce) { hadIce = cats[ICE].Count > 0; catCache.Clear(); }
    if ((cats[GRAVEL].Count > 0) != hadGravel) { hadGravel = cats[GRAVEL].Count > 0; catCache.Clear(); }
    // one assembler per block type - blueprint discovery only needs to probe each type once
    distinctAsm.Clear();
    foreach (var a in assemblers)
    {
        bool dup = false;
        foreach (var d in distinctAsm) if (d.BlockDefinition.ToString() == a.BlockDefinition.ToString()) { dup = true; break; }
        if (!dup) distinctAsm.Add(a);
    }
    // home network = where this PB's storage lives: a type container on the PB's own
    // grid that shares conveyors with another type container (or is the only one),
    // else the oldest type container. Machines and connectors on the PB's grid were
    // a fallback too - on a rotor subgrid those are often cut off from the base and
    // then nothing got sorted at all (thanks 0micron). Kept while it stays a type
    // container - a new home drops every cached reachability result
    var box = new List<IMyTerminalBlock>();
    for (int c = 0; c < NCAT; c++) foreach (var w in cats[c]) if (!box.Contains(w)) box.Add(w);
    var h = home != null && !home.Closed && box.Contains(home) ? home : null;
    foreach (var w in box)
    {
        if (h != null) break;
        if (w.CubeGrid != Me.CubeGrid) continue;
        bool ok = box.Count == 1;
        foreach (var o in box)
        {
            if (ok) break;
            if (o != w) try { ok = w.GetInventory(0).IsConnectedTo(o.GetInventory(0)); } catch { ok = true; }
        }
        if (ok) h = w;
    }
    if (h == null) foreach (var w in box) if (h == null || w.EntityId < h.EntityId) h = w;
    long hid = h == null ? 0 : h.EntityId;
    if (hid != homeId) { homeId = hid; reachCache.Clear(); }
    home = h;
    fillOrder.Clear();
    foreach (var w in box) fillOrder[w.EntityId] = OrderTag(w.CustomName);
    for (int c = 0; c < NCAT; c++) cats[c].Sort((a, z) => { int oa = Order(a), oz = Order(z); return oa != oz ? oa.CompareTo(oz) : a.CustomName.CompareTo(z.CustomName); });
    // precomputed sort keys - the old comparator called GetInventory on every
    // compare, which alone could overrun on hundreds of untagged containers
    var vol = new Dictionary<long,double>();
    foreach (var u in untagged) vol[u.EntityId] = (double)u.GetInventory(0).MaxVolume;
    untagged.Sort((a, z) => vol[z.EntityId].CompareTo(vol[a.EntityId]));
    craftLCDs.Clear();
    GridTerminalSystem.GetBlocksOfType(craftLCDs, p => p.IsSameConstructAs(Me) && !otherGrids.Contains(p.CubeGrid) && p.CustomName.Contains(CRAFT_KEY));
    // "Autocrafting 1", "Autocrafting 2"... panels follow the number AFTER the
    // keyword, whatever the rest of the block name looks like (thanks Lord Byte)
    craftLCDs.Sort((a, z) => { int na = CraftOrd(a.CustomName), nz = CraftOrd(z.CustomName); return na != nz ? na.CompareTo(nz) : a.CustomName.CompareTo(z.CustomName); });
    return true;
}

bool HasTag(IMyTerminalBlock b, string[] tags)
{
    foreach (var t in tags)
        if (b.CustomName.Contains(t) || b.CustomData.Contains(t)) return true;
    return false;
}

bool ContainsAny(string s, string[] tags)
{
    foreach (var t in tags) if (s.Contains(t)) return true;
    return false;
}

// item counting is chunked like Scan: a 1000+ inventory base can never push one
// tick past the instruction limit (thanks EBALL360). Partial counts accumulate
// in stockTmp and only replace the live stock once the pass is complete.
bool Count()
{
    if (countPass == 0 && countPos == 0) { stockTmp.Clear(); stockTmpC.Clear(); }
    var items = new List<MyInventoryItem>();
    while (countPass < 2)
    {
        var list = countPass == 0 ? allInv : specials;
        for (; countPos < list.Count; countPos++)
        {
            if (Runtime.CurrentInstructionCount > 32000 || Late()) return false;
            var b = list[countPos];
            if (b.CustomName.Contains(HIDDEN_KEY)) continue;
            // craftStock is what autocraft quotas see: by default docked ships don't
            // count (their stock leaves with them), turrets and Specials are
            // configurable (thanks Papa Murderdolls). A connector-joined STATION
            // grid can't fly off - it's part of the base and always counts,
            // or quotas get crafted again on top of it (thanks Kantorock).
            // Stock on another conveyor network belongs to that network (thanks EBALL360)
            bool forCraft = (craftCountDocked || b.IsSameConstructAs(Me) || b.CubeGrid.IsStatic) && Island(b)
                && (craftCountGuns || !(b is IMyUserControllableGun))
                && (countPass == 0 || craftCountSpecials);
            for (int q = 0; q < b.InventoryCount; q++)
            {
                items.Clear(); b.GetInventory(q).GetItems(items);
                foreach (var it in items)
                {
                    double a = (double)it.Amount;
                    if (stockTmp.ContainsKey(it.Type)) stockTmp[it.Type] += a; else stockTmp[it.Type] = a;
                    if (forCraft) { if (stockTmpC.ContainsKey(it.Type)) stockTmpC[it.Type] += a; else stockTmpC[it.Type] = a; }
                }
            }
        }
        countPos = 0; countPass++;
    }
    countPass = 0;
    stock.Clear();
    foreach (var kv in stockTmp) stock[kv.Key] = kv.Value;
    craftStock.Clear();
    foreach (var kv in stockTmpC) craftStock[kv.Key] = kv.Value;
    // a crop and its seed pack share one SubtypeId under different types - the
    // bare name must ALWAYS mean the non-seed item and never flip between the
    // two with dictionary order, or counts oscillate forever (thanks Oxnard).
    // Seeds are reachable by their qualified name: SeedItem/Mushroom
    byName.Clear();
    foreach (var t in stock.Keys)
    {
        string shortTy = t.TypeId.Replace("MyObjectBuilder_", "");
        if (shortTy != "SeedItem" && shortTy != "Seed" && shortTy != "Seeds") byName[t.SubtypeId] = t;
        byName[shortTy + "/" + t.SubtypeId] = t;
    }
    foreach (var t in stock.Keys)
        if (!byName.ContainsKey(t.SubtypeId)) byName[t.SubtypeId] = t;
    // "Gravel=All" on a Special container - the item is really Ingot/Stone
    var gravel = MyItemType.MakeIngot("Stone");
    if (stock.ContainsKey(gravel)) byName["Gravel"] = gravel;
    // ore and ingot share a name too: a bare metal is the ingot, even while none is in stock
    // (Iron=All filled up with ore then), and bare Stone is the ore
    MyItemType was;
    foreach (var t in stock.Keys) if (t.TypeId.EndsWith("_Ingot") && byName[t.SubtypeId].TypeId.EndsWith("_Ore")) byName[t.SubtypeId] = t;
    foreach (var m in new[] { "Iron","Nickel","Cobalt","Silicon","Uranium","Silver","Gold","Platinum","Magnesium" })
        if (!byName.TryGetValue(m, out was) || was.TypeId.EndsWith("_Ore")) byName[m] = MyItemType.MakeIngot(m);
    if (!byName.TryGetValue("Stone", out was) || was.TypeId.EndsWith("_Ingot")) byName["Stone"] = MyItemType.MakeOre("Stone");
    return true;
}

bool Assign()
{
    if (autoAssignContainers)
    {
        for (int c = 0; c < NCAT; c++)
        {
            if (c == ICE || c == GRAVEL) continue;   // opt-in, never auto-assigned
            bool need = cats[c].Count == 0;
            if (!need)
            {
                need = true;
                foreach (var w in cats[c]) if (HasSpace(w.GetInventory(0))) { need = false; break; }
            }
            if (!need) continue;
            // decorative lockers/cabinets have inventories but no conveyor ports -
            // only assign containers that are actually reachable through conveyors.
            // Biggest box goes first, so a huge gravel-only modded box used to get
            // tagged for something it can't hold (thanks EBALL360)
            IMyCargoContainer box = null;
            foreach (var u in untagged) { if (Fits(u.GetInventory(0), catProbe[c]) && Reachable(u)) { box = u; break; } }
            if (box == null) { Warn("No conveyor-connected cargo container free to assign for '" + catKeys[c] + "'!"); continue; }
            untagged.Remove(box);
            box.CustomName = box.CustomName + " " + catKeys[c];
            cats[c].Add(box);
            Act("Assigned '" + box.CustomName + "' for " + catKeys[c]);
        }
    }
    if (showFillLevel)
    {
        for (int c = 0; c < NCAT; c++)
            foreach (var w in cats[c])
            {
                var inv = w.GetInventory(0);
                string nm = System.Text.RegularExpressions.Regex.Replace(w.CustomName, @"\s*\(\d+\.?\d*%\)", "");
                string want = nm + " (" + Pct((double)inv.CurrentVolume, (double)inv.MaxVolume) + ")";
                if (w.CustomName != want) w.CustomName = want;
            }
    }
    return true;
}
