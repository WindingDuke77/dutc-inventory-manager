// ---------- MODULE: item sorting + special containers ----------

bool Sort()
{
    if (!sortItems) return true;
    moved = 0;
    var items = new List<MyInventoryItem>();
    for (; sortIdx < allInv.Count; sortIdx++)
    {
        if (moved >= maxMovesPerTick || Runtime.CurrentInstructionCount > 35000 || Late()) return false;
        var b = allInv[sortIdx];
        if (b is IMyReactor) continue;
        if (b is IMyUserControllableGun) continue;
        if (b is IMyShipWelder && (excludeWelders || IsBaR(b))) continue;
        if (excludeGrinders && b is IMyShipGrinder) continue;
        if (excludeDrills && b is IMyShipDrill) continue;
        if (b.CustomName.Contains(HIDDEN_KEY)) continue;
        // storage blocks with no conveyor ports (armories, lockers, freight racks...)
        // are skipped silently - no "No conveyor path" spam (thanks Mortus Eclipse)
        if (!Reachable(b)) continue;
        bool foreignGrid = !b.IsSameConstructAs(Me);
        var inv = b.GetInventory(SrcInvIndex(b));
        if (inv.ItemCount == 0) continue;
        items.Clear(); inv.GetItems(items);
        for (int i = items.Count - 1; i >= 0; i--)
        {
            if (Late()) return false;
            var it = items[i];
            int c = Cat(it.Type);
            if (c < 0) continue;
            if (b is IMyGasGenerator && (IsIce(it.Type) || !IceGen(b))) continue;
            // already in a box of its type: only moves up into one with a better [P#] tag (thanks Lanski)
            IMyTerminalBlock up = null;
            if (IsCat(b, c))
            {
                if (Order(b) <= Order(cats[c][0])) continue;
                up = DestFor(c, b, it.Type);
                if (up == null || Order(up) >= Order(b)) continue;
            }
            if (foreignGrid && b.CustomName.Contains(catKeys[c])) continue; // respect docked ships' own type containers
            IMyInventory dst = null; string dstName = ""; long dstId = 0;
            if (up == null && c == BOTTLE && fillBottles && !(b is IMyGasTank) && Tankable(it.Type))
            {
                var tk = FindTank(it.Type);
                if (tk != null) { dst = tk.GetInventory(0); dstName = tk.CustomName; dstId = tk.EntityId; }
            }
            if (dst == null)
            {
                var w = up ?? DestFor(c, b, it.Type);
                if (w == null)
                {
                    Warn(DestFor(c, b) == null ? "All '" + catKeys[c] + "' containers are full!" : "No '" + catKeys[c] + "' container accepts " + it.Type.SubtypeId);
                    continue;
                }
                dst = w.GetInventory(0); dstName = w.CustomName; dstId = w.EntityId;
            }
            if (!CanMove(inv, b.EntityId, dst, dstId, it.Type))
            {
                Warn("No conveyor path: '" + b.CustomName + "' -> '" + dstName + "'");
                continue;
            }
            if (inv.TransferItemTo(dst, i, null, true))
            {
                moved++;
                Act(it.Type.SubtypeId + ": " + StripPct(b.CustomName) + " -> " + StripPct(dstName));
            }
            if (moved >= maxMovesPerTick) break;
        }
    }
    sortIdx = 0;
    return true;
}

// "unload" on a ship's PB: everything in this grid's cargo and connectors goes to
// the docked grid's cargo (its matching type container first) - the ship's own
// type tags included. Specials keep their loadout (thanks EBALL360)
bool Unload()
{
    var away = new List<IMyTerminalBlock>();
    foreach (var w in allInv) if (w is IMyCargoContainer && !w.IsSameConstructAs(Me) && Island(w) && Mate(w)) away.Add(w);
    if (away.Count == 0) { Warn("Unload: no docked grid with cargo in reach"); shipMode = 0; return true; }
    var items = new List<MyInventoryItem>();
    for (; unIdx < allInv.Count; unIdx++)
    {
        var b = allInv[unIdx];
        if (!b.IsSameConstructAs(Me) || !(b is IMyCargoContainer || b is IMyShipConnector) || b.CustomName.Contains(HIDDEN_KEY)) continue;
        var inv = b.GetInventory(0);
        items.Clear(); inv.GetItems(items);
        for (int i = items.Count - 1; i >= 0; i--)
        {
            if (Runtime.CurrentInstructionCount > 40000 || Late()) return false;
            var t = items[i].Type;
            int c = Cat(t);
            IMyTerminalBlock dst = null;
            foreach (var w in away)
            {
                var wi = w.GetInventory(0);
                if (!HasSpace(wi) || !Fits(wi, t)) continue;
                dst = w;
                if (c >= 0 && w.CustomName.Contains(catKeys[c])) break;
            }
            if (dst == null) { Warn("Unload: docked grid is full"); shipMode = 0; return true; }
            if (CanMove(inv, b.EntityId, dst.GetInventory(0), dst.EntityId, t) && inv.TransferItemTo(dst.GetInventory(0), i, null, true))
                Act(t.SubtypeId + ": " + StripPct(b.CustomName) + " -> " + StripPct(dst.CustomName));
        }
    }
    Act("Unload done");
    shipMode = 0;
    return true;
}

// Even split: every item spread equally across all containers of its type.
// 9 tools in 3 Tools containers -> 3 each. Only among boxes with the same [P#] tag.
bool Balance()
{
    if (!balanceTypeContainers) return true;
    var items = new List<MyInventoryItem>();
    for (int c = 0; c < NCAT; c++)
    for (int g = 0; g < cats[c].Count; g++)
    {
        int order = Order(cats[c][g]);
        // cats is sorted by order, so the group's first box handles all of it
        if (g > 0 && Order(cats[c][g - 1]) == order) continue;
        var group = cats[c].FindAll(w => Order(w) == order);
        int n = group.Count;
        if (n < 2) continue;
        var totals = new Dictionary<MyItemType, double>();
        foreach (var w in group)
        {
            if (Runtime.CurrentInstructionCount > 30000 || Late()) return true;
            items.Clear(); w.GetInventory(0).GetItems(items);
            foreach (var it in items)
            {
                if (Cat(it.Type) != c) continue;
                double a; totals.TryGetValue(it.Type, out a);
                totals[it.Type] = a + (double)it.Amount;
            }
        }
        foreach (var kv in totals)
        {
            var t = kv.Key;
            double avg = kv.Value / n;
            double tol = Math.Max(1, avg * 0.05);
            foreach (var rich in group)
            {
                var rInv = rich.GetInventory(0);
                double cur = (double)rInv.GetItemAmount(t);
                if (cur <= avg + tol) continue;
                foreach (var poor in group)
                {
                    if (poor == rich) continue;
                    var pInv = poor.GetInventory(0);
                    double pc = (double)pInv.GetItemAmount(t);
                    if (pc >= avg - tol) continue;
                    if (!HasSpace(pInv) || !Fits(pInv, t)) continue;
                    if (Runtime.CurrentInstructionCount > 28000 || Late()) return true;
                    double move = Math.Floor(Math.Min(cur - avg, avg - pc) + 0.001);
                    if (move < 1) continue;
                    cur -= PushFrom(rInv, t, move, pInv);
                    if (cur <= avg + tol) break;
                }
            }
            if (Runtime.CurrentInstructionCount > 30000 || Late()) return true;
        }
    }
    return true;
}

// IIM-compatible modes: item=100 (normal), item=100M (minimum), item=100L (limiter), item=All
bool SpecialFill()
{
    for (; specialIdx < specials.Count; specialIdx++)
    {
        if (Runtime.CurrentInstructionCount > 30000 || Late()) return false;
        var b = specials[specialIdx];
        if (!Island(b) || (shipMode == 2 && !b.IsSameConstructAs(Me))) continue;
        var inv = b.GetInventory(0);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool others = false;
        foreach (var raw in b.CustomData.Split('\n'))
        {
            var l = raw.Trim();
            if (l.Length == 0 || l.StartsWith("#") || l.StartsWith("@") || l.StartsWith("-")) continue;
            int eq = l.IndexOf('=');
            if (eq <= 0) continue;
            string name = l.Substring(0, eq).Trim();
            string val = l.Substring(eq + 1).Trim().ToLower();
            if (name.Equals("Others", StringComparison.OrdinalIgnoreCase)) { others = val == "0"; continue; }
            names.Add(name);
            MyItemType t;
            if (!byName.TryGetValue(name, out t)) continue;
            double want = 0; string mode = "n";
            if (val.Contains("all")) { want = 1000000000; mode = "a"; }
            else
            {
                // "1,000" means a thousand, not one (a dot can be a decimal here, so only commas go)
                val = System.Text.RegularExpressions.Regex.Replace(val, @"(?<=\d),(?=\d{3}(\D|$))", "");
                if (!double.TryParse(System.Text.RegularExpressions.Regex.Match(val, @"\d+\.?\d*").Value, out want)) continue;
                if (val.Contains("m")) mode = "m";
                else if (val.Contains("l")) mode = "l";
            }
            double cur = (double)inv.GetItemAmount(t);
            if (mode != "l" && cur < want - 0.01)
            {
                if (!HasSpace(inv)) continue;
                double got = PullTo(inv, t, want - cur, b);
                if (mode != "a" && got < want - cur - 0.01)
                    Warn("'" + StripPct(b.CustomName) + "' missing " + Math.Round(want - cur - got) + " " + name);
            }
            else if ((mode == "n" || mode == "l") && cur > want + 0.01)
            {
                int c = Cat(t);
                if (c < 0) continue;
                var w = DestFor(c, b, t);
                if (w != null) PushFrom(inv, t, cur - want, w.GetInventory(0));
            }
        }
        // Others=0: everything without its own line goes to storage (thanks Nimizz)
        if (!others) continue;
        var items = new List<MyInventoryItem>();
        inv.GetItems(items);
        foreach (var it in items)
        {
            // break, not return: a retry would start this box over and could stick here
            if (Runtime.CurrentInstructionCount > 30000 || Late()) break;
            int c = Cat(it.Type);
            if (c < 0 || SpecialLists(names, it.Type.TypeId.Replace("MyObjectBuilder_", ""), it.Type.SubtypeId)) continue;
            var w = DestFor(c, b, it.Type);
            if (w == null) { Warn("No room in '" + catKeys[c] + "' for " + it.Type.SubtypeId + " from '" + StripPct(b.CustomName) + "'"); continue; }
            if (!CanMove(inv, b.EntityId, w.GetInventory(0), w.EntityId, it.Type)) Warn("No conveyor path: '" + b.CustomName + "' -> '" + w.CustomName + "'");
            else if (inv.TransferItemTo(w.GetInventory(0), it)) Act(it.Type.SubtypeId + ": " + StripPct(b.CustomName) + " -> " + StripPct(w.CustomName));
        }
    }
    specialIdx = 0;
    return true;
}

// does a Special container's list have a line for this item? A bare name covers every type that shares it
bool SpecialLists(HashSet<string> names, string ty, string sub)
{
    return names.Contains(sub) || names.Contains(ty + "/" + sub) || (ty == "Ingot" && sub == "Stone" && names.Contains("Gravel"));
}
