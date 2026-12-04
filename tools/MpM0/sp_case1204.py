"""feedback-1204-160 (1.6.0, player report 2026-12-04): the weapon case gave other mods' items and unknown blocks; the
workbench should list the guns by crafting level. Real game, isolated copy, muted.

The cause: entering a world rebuilds every block and gives the mod blocks the numbers saved in that world
(SubsystemBlocksManager.Initialize -> BlocksManager.InitializeBlocks), while the case rewards kept the values resolved at the
main menu. A world saved under another mod set has the CS blocks on other numbers, so those values named other mods' blocks
or empty numbers.

Two game starts on ONE world (the runtime lock is taken once, so the world folder stays between them):
  1  CS only: new survival world, saved, closed. Its Project.xml then gets every CS block number moved to 700 and up, as a
     world saved with other mods in front of CS would have them.
  2  CS and a third-party block mod (Terraria Crafting Table: its block takes a freed old CS number in this world). In the
     world: the case rewards against the blocks loaded now, 4000 seeded rolls at level 20, 20 real openings (the case
     block's own OnUse, the real dialog, the claim into the inventory) with every reel card checked, pictures of a roll;
     the workbench opened through its block, the order of its gun recipes, pictures of two gun tabs.
The same run on the delivered 1.6.0 shows the fault; on the candidate it must be gone.

Usage: M0_ENGINE=131 python sp_case1204.py <label> <core package>[+<package>...] <block mod package> [expect: fixed|fault]
Package arguments are paths (keep them ASCII in job command lines). The player's own Mods and worlds are never used.
"""
import json, shutil, sys, time, xml.etree.ElementTree as ET
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent))
import m0
from m0 import RESULTS, RUNS, sha, to_menu, poll
from mp_m1 import MAIN, KEEP_ACTIVE
from sp_gun_visuals import window_of, picture
from sp_engine_compat import STARTER_NONE, EMPTY, DURABLE, CLOSE_DIALOGS, open_bench

m0.firewall_preflight = lambda: {"skipped": "standalone sp run; no MP role started", "problems": []}
if not m0.MPBIN.exists():
    m0.MPBIN = m0.M0 / "no-mp-build"; m0.MPBIN.mkdir(parents=True, exist_ok=True)

MUTE = 'Game.SettingsManager.SoundsVolume = 0f; Game.SettingsManager.MusicVolume = 0f; return "muted";'
WORLD = MAIN + 'var dir = project.FindSubsystem<Game.SubsystemGameInfo>(true).DirectoryName; return dir + "|" + Engine.Storage.GetSystemPath(dir);'
SAVE = 'Game.GameManager.SaveProject(true, true); return "saved";'
OTHER = "TerrariaCraftingTableBlock"
NUMBERS = ('return string.Join(",", new[] { "ScGunBlock", "ScKnifeBlock", "ScCaseBlock", "ScWeaponMaterialBlock", "ScAmmoBlock", "ScGunSkinTemplateBlock", "' + OTHER + '" }'
           '.Select(n => n + "=" + Game.BlocksManager.GetBlockIndex(n, false)));')
LOAD = ('Game.WorldsManager.UpdateWorldsList(); var w = Game.WorldsManager.WorldInfos.FirstOrDefault(x => x.DirectoryName == $s0); '
        'if (w == null) return "no world " + $s0; Game.ScreensManager.SwitchScreen("GameLoading", w, null); return "loading " + w.DirectoryName;')
# null when the reward's value names its own block and that block is vanilla or CS; else what the value names now.
BAD = ('System.Func<Game.RewardDefinition, string> Bad = r => { int c = Game.Terrain.ExtractContents(r.GetItemValue()); '
       'var b = c >= 0 && c < Game.BlocksManager.Blocks.Length ? Game.BlocksManager.Blocks[c] : null; if (b == null) return "null#" + c; '
       'bool own = b.GetType().Assembly == typeof(Game.BlocksManager).Assembly || b.GetType().Assembly.GetName().Name.StartsWith("ScCsgo"); '
       'return c > 0 && b.GetType().Name == r.Block && own ? null : b.GetType().Name + "#" + c + "(" + r.Block + ")"; }; ')
SURV = 'var def = Game.CaseRegistry.All.First(c => string.Equals(c.Id, "survivor", System.StringComparison.OrdinalIgnoreCase)); '
STALE = BAD + SURV + ('var bad = def.Rewards.Select(Bad).Where(x => x != null).ToArray(); '
                      'return def.Rewards.Count + " rewards, stale " + bad.Length + " [" + string.Join(", ", bad.GroupBy(x => x.Split(\'#\')[0]).Select(q => q.Key + " x" + q.Count())) + "] e.g. " + string.Join("; ", bad.Take(5));')
ROLLS = MAIN + BAD + SURV + (
    'pl.PlayerData.Level = 20f; var ok = Game.CsCaseRewards.EligibleFor(20); var rnd = new System.Random(1204); int n = 4000, winners = 0, cards = 0; '
    'var names = new System.Collections.Generic.Dictionary<string, int>(); '
    'for (int i = 0; i < n; i++) { var roll = Game.CaseRoller.RollFor(def, ok, rnd); var x = Bad(roll.Reward); if (x != null) { winners++; var k = x.Split(\'#\')[0]; names[k] = names.TryGetValue(k, out var m) ? m + 1 : 1; } '
    'foreach (var r in roll.Reel) if (Bad(r) != null) cards++; } '
    'return "n " + n + " badWinners " + winners + " badReelCards " + cards + " [" + string.Join(", ", names.Select(p => p.Key + " x" + p.Value)) + "]";')
CLEAR = MAIN + 'var inv = pl.ComponentMiner.Inventory; for (int s = 0; s < inv.SlotsCount; s++) inv.RemoveSlotItems(s, inv.GetSlotCount(s)); return "cleared";'
# One real opening: a case in the active slot, the case block's own OnUse (the real roll), the real dialog's roll checked.
OPEN = MAIN + BAD + (
    'pl.PlayerData.Level = 20f; var inv = pl.ComponentMiner.Inventory; for (int s = 0; s < inv.SlotsCount; s++) inv.RemoveSlotItems(s, inv.GetSlotCount(s)); '
    'inv.AddSlotItems(0, Game.CaseAcquisition.CaseValue(), 1); inv.ActiveSlotIndex = 0; '
    'var beh = project.FindSubsystem<Game.SubsystemScCaseBlockBehavior>(true); var cam = pl.GameWidget.ActiveCamera; '
    'bool used = beh.OnUse(new Engine.Ray3(cam.ViewPosition, cam.ViewDirection), pl.ComponentMiner); '
    'var d = Game.DialogsManager.Dialogs.OfType<Game.CaseOpeningDialog>().LastOrDefault(); if (d == null) return "no dialog (used " + used + ")"; '
    'var roll = (Game.CaseRoll)typeof(Game.CaseOpeningDialog).GetField("m_roll", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(d); '
    'var cards = roll.Reel.Select(Bad).Where(x => x != null).ToArray(); '
    'return "winner " + roll.Reward.Block + " " + (Bad(roll.Reward) ?? "ok") + " | badCards " + cards.Length + " " + string.Join(";", cards.Distinct().Take(4));')
FINISH = ('var d = Game.DialogsManager.Dialogs.OfType<Game.CaseOpeningDialog>().LastOrDefault(); if (d == null) return "none"; '
          'typeof(Game.CaseOpeningDialog).GetMethod("FinishAnimation", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(d, null); return "finished";')
# The claim goes through the behaviour's own handler (GrantReward): what landed in the inventory or at the feet.
CLAIM = MAIN + ('var d = Game.DialogsManager.Dialogs.OfType<Game.CaseOpeningDialog>().LastOrDefault(); if (d == null) return "none"; '
                'typeof(Game.CaseOpeningDialog).GetMethod("ClaimAndDismiss", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(d, null); '
                'var inv = pl.ComponentMiner.Inventory; return string.Join(";", Enumerable.Range(0, inv.SlotsCount).Where(i => inv.GetSlotCount(i) > 0).Select(i => { var v = inv.GetSlotValue(i); '
                'var b = Game.BlocksManager.Blocks[Game.Terrain.ExtractContents(v)]; bool own = b.GetType().Assembly == typeof(Game.BlocksManager).Assembly || b.GetType().Assembly.GetName().Name.StartsWith("ScCsgo"); '
                'return b.GetType().Name + (own && !(b is Game.AirBlock) ? "" : "!FOREIGN") + " x" + inv.GetSlotCount(i) + " " + b.GetDisplayName(null, v); }));')
BENCH = MAIN + ('var p = pl.ComponentBody.Position; int bx = (int)System.MathF.Floor(p.X) + 2, by = (int)System.MathF.Floor(p.Y), bz = (int)System.MathF.Floor(p.Z); '
                'project.FindSubsystem<Game.SubsystemTerrain>(true).ChangeCell(bx, by, bz, Game.Terrain.MakeBlockValue(Game.BlocksManager.GetBlockIndex<Game.ScWeaponWorkbenchBlock>(true))); '
                'return bx + " " + by + " " + bz;')
def tab(name): return ('var d = Game.DialogsManager.Dialogs.OfType<Game.ScWorkbenchSelectionDialog>().LastOrDefault(); if (d == null) return "no workbench dialog"; var t = d.GetType(); '
                       f't.GetMethod("Filter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(d, new object[] {{ "{name}" }}); '
                       'var list = (Game.ListPanelWidget)t.GetField("m_list", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(d); list.ScrollPosition = 0; '
                       'return string.Join(" ", list.Items.OfType<Game.ScWeaponCrafting.Entry>().Select(e => (e.Knife ? "knife-" : "") + e.Name + ":" + e.Level));')


def shift_cs_numbers(system_dir):
    """Every CS block number in the saved world moved to 700 and up (a backup of the file stays beside it)."""
    path = Path(system_dir) / "Project.xml"; shutil.copyfile(path, path.with_name("Project.xml.before-case1204"))
    tree = ET.parse(path); subs = tree.getroot().find("Subsystems")
    group = next(e for e in subs.findall("Values") if e.get("Name") == "BlocksManager")
    values = group.findall("Value"); used = {int(v.get("Name")) for v in values}; moved = {}; nxt = 700
    for v in sorted(values, key=lambda v: int(v.get("Name"))):
        name, index = v.get("Value") or "", int(v.get("Name"))
        if index < 300 or not name.startswith("Sc") or name.startswith("ScTestAutomation"): continue
        while nxt in used: nxt += 1
        assert nxt < 1024, "no free block number"
        v.set("Name", str(nxt)); used.add(nxt); moved[name] = [index, nxt]; nxt += 1
    tree.write(path, encoding="utf-8", xml_declaration=True)
    return moved


def main(label, packages, block_mod, expect="fixed"):
    pkgs = [Path(p) for p in packages.split("+")]; mod = Path(block_mod)
    case_dir = RUNS / f"case1204-{label}-{time.strftime('%Y%m%d-%H%M%S')}"; (case_dir / "pictures").mkdir(parents=True)
    R = {"case": case_dir.name, "expect": expect, "packages": {p.name: sha(p) for p in pkgs + [mod]}, "checks": [], "pictures": [], "data": {}, "sessions": []}
    T0 = time.time()
    def step(name, value=None):
        R["data"][name] = value; print(f"[{round(time.time() - T0, 1)}] {name}: {str(value)[:700]}", flush=True); return value
    def check(name, ok, detail=""):
        R["checks"].append({"check": name, "ok": bool(ok), "detail": detail})
        print(("PASS " if ok else "FAIL ") + name + " :: " + str(detail)[:700], flush=True); return ok
    g = None; h = None
    def F(code, timeout=60): return g.func(code, timeout)
    def snap(name):
        try:
            im = picture(h); path = case_dir / "pictures" / f"{name}.jpg"; im.save(path, quality=88); R["pictures"].append(str(path)); return str(path)
        except Exception as e: R["pictures"].append(f"{name}: {e}"); return None
    def start(name, mods):
        game = m0.game(name, case_dir, mods); R["sessions"].append({"name": name, **game.engine_info()}); to_menu(game); game.func(MUTE); return game
    fixed = expect == "fixed"
    try:
        # ---- 1: CS only, new survival world, saved
        g = start("s1-cs", pkgs)
        m0.enter_world(g); F(KEEP_ACTIVE); F(MUTE); F(DURABLE); F(STARTER_NONE); F(CLOSE_DIALOGS); F(EMPTY); F(CLEAR)
        directory, system_dir = step("world", F(WORLD)).split("|", 1)
        step("s1 numbers", F(NUMBERS)); step("s1 stale", F(STALE))
        step("save", F(SAVE)); time.sleep(1); g.close(); g = None
        moved = step("moved CS numbers", shift_cs_numbers(system_dir))
        check("setup: the saved world's CS block numbers were moved", len(moved) >= 5, moved)

        # ---- 2: CS and the block mod; the moved world
        g = start("s2-cs-blockmod", pkgs + [mod])
        menu = step("s2 main-menu numbers", F(NUMBERS))
        m = g.mark(); step("load", F(m0.Call(LOAD, directory)))
        hit = g.wait(['Entered screen "Game"', "Loading World Failed"], 900, m); step("entered", hit)
        step("player", poll(g, m0.PLAYER_SPAWNED, lambda v: v == "True", 240)); F(KEEP_ACTIVE); F(MUTE); F(CLOSE_DIALOGS); F(EMPTY); F(CLEAR)
        h = window_of(g.proc.pid)
        world = step("s2 world numbers", F(NUMBERS))
        nums = lambda s: dict(x.split("=") for x in s.split(","))
        mn, wn = nums(menu), nums(world)
        check("setup: in this world the CS blocks have other numbers than at the main menu", all(mn[k] != wn[k] for k in ("ScGunBlock", "ScKnifeBlock", "ScCaseBlock")), {"menu": mn, "world": wn})
        check("setup: the block mod's block is loaded in this world", int(wn[OTHER]) > 0, wn)
        R["caseLogLines"] = [l for l in g.lines[m:] if "[ScCsgoBox]" in l][:20]
        stale = step("s2 stale", F(STALE)); n_stale = int(stale.split("stale ")[1].split()[0])
        rolls = step("s2 rolls", F(ROLLS, 180)); parts = rolls.split()
        bad_winners, bad_cards = int(parts[parts.index("badWinners") + 1]), int(parts[parts.index("badReelCards") + 1])
        openings, claims = [], []
        for i in range(20):
            o = F(OPEN); openings.append(o)
            if i == 0: time.sleep(1.5); snap("open-rolling")
            F(FINISH); time.sleep(.5)
            if i == 0: snap("open-result")
            claims.append(F(CLAIM)); F(CLOSE_DIALOGS)
        step("openings", openings); step("claims", claims)
        open_bad = [o for o in openings if not o.startswith("winner ") or " ok |" not in o or "badCards 0" not in o]
        claim_bad = [c for c in claims if "!FOREIGN" in c or not c or c == "none"]
        if fixed:
            check("the case's rewards all name their own vanilla or CS block in this world", n_stale == 0, stale)
            check("4000 rolls at Lv20: no winner and no reel card names another block", bad_winners == 0 and bad_cards == 0, rolls)
            check("20 real openings: every winner and every reel card is a vanilla or CS item", not open_bad, open_bad or openings[:3])
            check("20 real claims: everything received is a vanilla or CS item", not claim_bad, claim_bad or claims[:3])
        else:
            check("fault reproduced: rewards name other blocks in this world", n_stale > 0, stale)
            check("fault reproduced: rolls draw other blocks", bad_winners > 0, rolls)
            check("fault reproduced: real openings show other blocks", bool(open_bad), open_bad[:3])
        F(CLEAR)

        # ---- the workbench
        bx, by, bz = step("bench", F(BENCH)).split()
        opened = step("open the workbench", F(open_bench(bx, by, bz)))
        check("the workbench dialog opens", opened.endswith("True"), opened)
        time.sleep(1.0)
        order = step("all tab", F(tab("全部"))).split()
        guns = [(e.split(":")[0], int(e.split(":")[1])) for e in order if not e.startswith("knife-")]
        knives = [e for e in order if e.startswith("knife-")]
        sorted_ok = all(a[1] <= b[1] for a, b in zip(guns, guns[1:]))
        for t, short in (("冲锋枪", "smg"), ("步枪", "rifle")):
            step(f"tab {t}", F(tab(t))); time.sleep(1.0); snap(f"workbench-{short}")
        if fixed:
            check("the workbench lists the guns by crafting level (knives first)", sorted_ok and len(guns) == 35 and order[:len(knives)] == knives, " ".join(order))
        else:
            check("before: the workbench's guns are not in level order", not sorted_ok, " ".join(order))
        step("closed", F(CLOSE_DIALOGS))
        R["s2Errors"] = [l for l in g.lines if "[Error]" in l][:30]
    except Exception as e:
        check("run completed", False, f"{type(e).__name__}: {e}")
    finally:
        if g is not None:
            try: g.close()
            except Exception: pass
        m0.RUNTIME_OWNER.release()
    RESULTS.mkdir(parents=True, exist_ok=True)
    failed = [c["check"] for c in R["checks"] if not c["ok"]]
    out = RESULTS / f"case1204-{label}.json"; out.write_text(json.dumps(R, ensure_ascii=False, indent=1), "utf-8")
    print(f"SUMMARY engine {m0.ENGINE}; {len(R['checks']) - len(failed)}/{len(R['checks'])} checks; failed {failed}; errors {len(R.get('s2Errors', []))}; {out}", flush=True)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(*sys.argv[1:]))
