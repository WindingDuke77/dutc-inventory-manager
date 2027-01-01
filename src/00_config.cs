// ========================================
//         DUTC INVENTORY  v2.8.0
// ========================================
// One script runs the base: sorting, autocrafting, refineries, ice, uranium,
// turret ammo, bottles and sprite LCDs. Drop-in for Isy's IIM setups (same
// keywords, LCD tags, Special and autocrafting formats).
// Full guide: Steam Workshop page "DUTC Inventory Manager"
// Source: github.com/WindingDuke77/dutc-inventory-manager
//
// QUICK START
// 1. Paste into a Programmable Block. Runs by itself, no argument needed.
// 2. Name cargo containers: Ores / Ingots / Components / Tools / Ammo / Bottles
//    (or let the script auto-assign them)
//    Fill order: add [P1], [P2]... to the names, like in Isy's. Ores [P1] fills first and the rest
//    goes to Ores [P2]. [PMax] = before all others, [PMin] = last, no tag = after the numbered ones
// 3. LCD tags (add to any LCD or cockpit name):
//      DUTC-main  (or IIM-main)       = status overview
//      DUTC-inv   (or IIM-inventory)  = item lists, filters in Custom Data
//                   long list? add "DUTC-inv 2", "DUTC-inv 3"... with EMPTY Custom Data
//      DUTC-warn  (or IIM-warnings)   = warnings
//      DUTC-act   (or IIM-actions)    = action log
//      Autocrafting                   = stock screen, edit wanted amounts in its CUSTOM DATA
//    Cockpit screens: DUTC-main:1 = second screen, :2 = third, etc.
// 4. Arguments (optional): pause / resume / reset
//      items <text>  = list stock item ids matching the text (find exact names)
//      bp <name>     = probe a blueprint name + show visible assembler types
//      bps           = list blueprints seen queued by hand (exact names to copy)
//      unload / load = on a docked ship's PB: empty its cargo into the other grid /
//                      fill its Special containers from the other grid right now
// 5. Multiple grids each running this script can dock safely: they elect ONE
//    active manager automatically (station beats ship, then lowest id wins).
//    The other instance goes standby but keeps its screens and machine refills.
//    To pick the manager yourself, put priority=10 in a PB's Custom Data: the
//    highest number wins, a PB without the line counts as 0.
//    Grids attached WITHOUT a conveyor link (space elevator tether...) each keep
//    their own active instance that manages its own conveyor network.
//
// ---------------- CONFIG ----------------

string ORE_KEY = "Ores";
string INGOT_KEY = "Ingots";
string COMP_KEY = "Components";
string TOOL_KEY = "Tools";
string AMMO_KEY = "Ammo";
string BOTTLE_KEY = "Bottles";
string FOOD_KEY = "Food";           // food, ingredients and seeds get their own container type
string ICE_KEY = "Ice";             // OPTIONAL: tag a container "Ice" and all ice routes there instead
                                    // of Ores (dedicated H2/O2 refuel bays). Never auto-assigned -
                                    // no Ice container means ice sorts into Ores as always.
string GRAVEL_KEY = "Gravel";       // OPTIONAL: tag a container "Gravel" and all gravel routes there instead
                                    // of Ingots (gravel-only modded boxes). Never auto-assigned either.
// items that always count as Food no matter what internal type their mod gives them
string[] foodItems = { "Algae", "Grain" };
// name fragments that mark an item as Food when its mod uses a generic item type
// (vegetables etc. - thanks Lord Byte). Case-insensitive, checked only for items
// that didn't already match a real category - extend freely.
string[] foodWords = { "Apple","Banana","Berry","Bread","Cabbage","Carrot","Cheese","Coffee","Cola","Corn","Cucumber","Egg","Fish","Flour","Fruit","Herb","Honey","Kale","Lettuce","Meal","Meat","Melon","Milk","Mushroom","Oat","Onion","Pepper","Potato","Pumpkin","Ration","Rice","Salad","Sausage","Soup","Soy","Stew","Sugar","Tomato","Veg","Wheat" };

string SPECIAL_KEY = "Special";
string HIDDEN_KEY = "Hidden";
string MANUAL_KEY = "!manual";
string[] lockedKeywords = { "Locked", "Control Station", "Control Seat", "Safe Zone" };
// same as Locked, but by block type: modded machines that stock their own input and got it
// sorted back out (Terraforming Mod, thanks Align). Matches block name or subtype
string[] lockedBlocks = { "ElectrolysisPlant", "IceFurnace", "SeedBank" };
string NO_SORT_CONNECTOR = "[No Sorting]";
string NO_IIM_CONNECTOR = "[No IIM]";

bool sortItems = true;              // master switch for sorting
bool includeDockedGrids = true;     // pull items from docked ships (protect one with [No Sorting] / [No IIM])
bool autoAssignContainers = true;   // auto-tag a cargo container when a type is missing/full
// blocks that must NEVER be used as storage (not auto-assigned, keyword tags ignored)
// but still get emptied by sorting. Matches block name or subtype, e.g. "Cargo Terminal"
string[] storageBlacklist = { };
// if non-empty, ONLY blocks matching one of these can be auto-assigned as type containers
string[] storageWhitelist = { };
bool balanceTypeContainers = true;  // split items evenly across same-type containers (9 tools / 3 boxes = 3 each),
                                    // only between boxes with the same [P#] tag
bool showFillLevel = true;          // show (xx%) in type container names

bool fillBottles = true;            // route bottles through a tank with gas so they get refilled
bool refillStoredBottles = true;    // ALSO refill bottles already sitting in the Bottles container
int bottleRefillEvery = 30;         // every N script cycles (~2s per cycle); only containers with NEW bottles get cycled
// only these subtypes are cycled through tanks - modded bottle-TYPE items
// (powerbanks, shields, paint guns...) sort normally and never touch tanks
string[] tankableBottles = { "HydrogenBottle", "OxygenBottle" };

float UI_SCALE = 1.0f;              // sprite screen size multiplier (bigger text = fewer rows per screen)
                                    // per-screen override: put "UIScale=0.8" in that block's Custom Data

bool enableAutocrafting = true;
string CRAFT_KEY = "Autocrafting";  // LCD name keyword for the autocrafting screen(s)
                                    // multiple panels: "Autocrafting 1", "Autocrafting 2"... order
                                    // follows the number after the keyword
// deep modded-blueprint search needs NO setup: it runs automatically for any item
// whose wanted amount is above zero, and every result is remembered in Storage
// (survives recompiles and world reloads). Force one manually: Name=100 BP:Blueprint
double craftMargin = 0.05;          // D rows melt only above wanted*(1+margin); crafting always tops up to the EXACT quota
bool allowDisassembly = true;       // D modifier (Name=1000D): disassemble the excess above the wanted amount
// what counts toward autocraft quotas (sorting and the DUTC-inv screens always see everything):
bool craftCountDocked = false;      // items on DOCKED ships don't satisfy base quotas - they leave with the ship (thanks Papa Murderdolls)
                                    // connector-joined STATION grids always count, they can't leave
bool craftCountGuns = true;         // ammo already loaded in turrets and fixed guns counts
bool craftCountSpecials = true;     // items inside Special containers count

bool feedRefineries = true;         // keep refineries loaded with ore
                                    // ingot quotas: "Ingot/Iron=50000" on the Autocrafting Custom Data stops
                                    // feeding that ore at the target and resumes below it
bool balanceRefineries = true;      // equalize each ore across all refineries
bool sortRefineryQueue = true;      // put priority ore at the front

bool fillTurrets = true;            // keep turrets + fixed guns loaded (subgrids included)
double magsPerTurret = 20;          // magazines of each accepted ammo type per weapon
// refining order, top = first. Override WITHOUT recompiling: put a line like
// "OrePriority=Iron,Nickel,Cobalt" on the Autocrafting LCD's Custom Data -
// ores you leave out keep their default order at the end
List<string> orePriority = new List<string>{ "Stone","Iron","Nickel","Cobalt","Silicon","Uranium","Silver","Gold","Platinum","Magnesium","Scrap" };

bool iceBalancing = true;           // spread ice across O2/H2 generators
double iceBottleReserve = 240;      // liters kept free in each generator for bottles
// Irrigation Systems (farm water) get ice FIRST, keep their own conveyor pull and
// are never drained back to storage. Matches block name or subtype.
string[] irrigationBlocks = { "Irrigation" };
double irrigationIce = 0;           // ice kept in each one; 0 = keep it full (~27,000 = 45 min of water)
// reactors that burn ICE (Helios fusion and other mods) are detected by what their
// inventory accepts. They get ice before irrigation and O2/H2 generators.
double reactorIce = 0;              // 0 = keep each one full, own conveyor pull on, never drained.
                                    // above 0 = the script holds exactly that much in each (own pull
                                    // off, excess goes back to storage). 1 kg ice = 1 MWh on Helios.

bool uraniumBalancing = true;       // keep a fixed uranium amount in each reactor
double uraniumLarge = 100;          // per large-grid reactor
double uraniumSmall = 25;           // per small-grid reactor
bool uraniumDocked = false;         // true = also top up reactors on docked ships (never takes any back out).
                                    // A ship running its own copy of this script needs the same amounts set

bool assemblerCleanup = true;       // empty idle assemblers back into cargo
bool feedAssemblers = true;         // pre-stock assembler inputs with the ingots their queue needs
double feedQueueDepth = 100;        // stock ingots for this many queued crafts ahead
bool balanceAssemblers = true;      // idle assemblers take over queued work from busy ones (only amounts this script queued)

bool excludeWelders = true;         // don't drain welders (Build & Repair / Nanobot systems stock themselves)
bool excludeGrinders = false;       // don't drain grinders
bool excludeDrills = false;         // don't drain drills

string[] MAIN_TAGS = { "DUTC-main", "IIM-main" };
string[] INV_TAGS  = { "DUTC-inv", "IIM-inventory" };
string[] WARN_TAGS = { "DUTC-warn", "IIM-warnings" };
string[] ACT_TAGS  = { "DUTC-act", "IIM-actions" };

int maxMovesPerTick = 25;           // sorting transfers per run (performance)
int scanChunk = 250;                // blocks processed per tick while scanning (big-base safety)
double runBudgetMs = 8;             // real time per run before work continues next run: conveyor path
                                    // checks run inside the game and don't count toward the 50k limit

// ==== SCRIPT BODY (do not edit below) ====
