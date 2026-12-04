"""feedback-1205 (players: armour - diamond, iron and the CS protection - reduces too little against the field squads).
Real game, isolated copy, muted. Measures what one enemy rifle bullet (the hostile table's 2.2 against players, a body hit,
the same ScSurvivalBalance.BulletAttack with ScShotHits the squad's Shoot() builds, through ScDamageIndicator.AttackBody)
takes from a player in each outfit, at levels 1 and 21: 20 shots each, health refilled before every shot, the outfit and the
CS protection reset before each outfit. Reports the mean / min / max share of health per shot, how many of the 20 did no
harm, and what the torso piece and the CS protection have left.

Usage: M0_ENGINE=131 python sp_armor1205.py <label> <core package>[+<package>...] [power]
"""
import json, sys, time
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parent))
import m0
from m0 import RESULTS, RUNS, sha, to_menu, poll
from mp_m1 import MAIN, KEEP_ACTIVE
from sp_engine_compat import STARTER_NONE, EMPTY, CLOSE_DIALOGS, creature

m0.firewall_preflight = lambda: {"skipped": "standalone sp run; no MP role started", "problems": []}
if not m0.MPBIN.exists():
    m0.MPBIN = m0.M0 / "no-mp-build"; m0.MPBIN.mkdir(parents=True, exist_ok=True)

MUTE = 'Game.SettingsManager.SoundsVolume = 0f; Game.SettingsManager.MusicVolume = 0f; return "muted";'
CB = 'int cb = Game.BlocksManager.GetBlockIndex<Game.ClothingBlock>(true); System.Func<int, int> CV = i => Game.Terrain.MakeBlockValue(cb, 0, Game.ClothingBlock.SetClothingIndex(0, i)); '
NAMES = CB + ('return string.Join("; ", new[] { 3, 4, 9, 10, 19, 20, 21, 22 }.Select(i => { var d = Game.BlocksManager.Blocks[cb].GetClothingData(CV(i)); '
              'return i + "=" + Game.BlocksManager.Blocks[cb].GetDisplayName(null, CV(i)) + " " + d.Slot + " AP " + d.ArmorProtection + " St " + d.Sturdiness; }));')
OUTFITS = {"none": [], "iron": [10, 3, 4, 9], "diamond": [21, 19, 20, 22], "diamond-chest-only": [19]}


def outfit(items, cs):
    return MAIN + CB + (
        'var cl = pl.Entity.FindComponent<Game.ComponentClothing>(true); '
        'foreach (var s in new[] { Game.ClothingSlot.Head, Game.ClothingSlot.Torso, Game.ClothingSlot.Legs, Game.ClothingSlot.Feet }) cl.SetClothes(s, new System.Collections.Generic.List<int>()); '
        f'foreach (int i in new int[] {{ {", ".join(map(str, items))} }}) {{ var v = CV(i); cl.SetClothes(Game.BlocksManager.Blocks[cb].GetClothingData(v).Slot, new System.Collections.Generic.List<int> {{ v }}); }} '
        'var arm = project.FindSubsystem<Game.SubsystemScArmor>(true); string key = Game.SubsystemScArmor.PlayerKey(pl.PlayerData.PlayerIndex); arm.Remove(key); '
        f'if ("{cs}" != "None") arm.TryCreate(key, Game.ScArmorState.For(Game.ScArmorConfig.{cs})); '
        'return "outfit " + string.Join(",", new[] { Game.ClothingSlot.Head, Game.ClothingSlot.Torso, Game.ClothingSlot.Legs, Game.ClothingSlot.Feet }.SelectMany(s => cl.GetClothes(s)).Select(v => Game.ClothingBlock.GetClothingIndex(Game.Terrain.ExtractData(v)))) + " cs " + arm.Get(key).Encode();')


def level(n): return MAIN + f'pl.PlayerData.Level = {n}f; return "level " + pl.PlayerData.Level;'
FACTORS = MAIN + 'var f = pl.Entity.FindComponent<Game.ComponentFactors>(true); return System.FormattableString.Invariant($"resilience {f.ResilienceFactor:0.###} attackResilience {pl.ComponentHealth.AttackResilience:0.###}");'


def shots(owner_id, power, n=20):
    return MAIN + (
        f'var owner = project.Entities.FirstOrDefault(q => q.Id == {owner_id}); var hp = pl.ComponentHealth; var cl = pl.Entity.FindComponent<Game.ComponentClothing>(true); '
        'var arm = project.FindSubsystem<Game.SubsystemScArmor>(true); string key = Game.SubsystemScArmor.PlayerKey(pl.PlayerData.PlayerIndex); '
        'var d = new System.Collections.Generic.List<float>(); '
        f'for (int i = 0; i < {n}; i++) {{ hp.Health = 1f; var point = pl.ComponentBody.Position + new Engine.Vector3(0, 1f, 0); var dir = new Engine.Vector3(0, 0, 1); '
        f'var hits = new Game.ScShotHits(); hits.Add(Game.ScHitPart.Body, {power}f, point, dir); '
        'var a = new Game.ScSurvivalBalance.BulletAttack(pl.ComponentBody, owner, point, dir, hits.Total) { AttackSoundVolume = 0, Hits = hits }; '
        'Game.ScDamageIndicator.AttackBody(a); d.Add(1f - hp.Health); } hp.Health = 1f; '
        'string torso = string.Join(",", cl.GetClothes(Game.ClothingSlot.Torso).Select(v => Game.BlocksManager.Blocks[Game.Terrain.ExtractContents(v)].GetDamage(v) + "/" + Game.BlocksManager.Blocks[Game.Terrain.ExtractContents(v)].GetDurability(v))); '
        'return System.FormattableString.Invariant($"mean {d.Average():0.0000} min {d.Min():0.0000} max {d.Max():0.0000} zero {d.Count(x => x < 1e-6f)}/{d.Count} torsoDamage {torso} cs {arm.Get(key).Encode()}");')


BUDGET = ('var t = System.AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Game.ComponentTacticalEnemy")).FirstOrDefault(x => x != null); if (t == null) return "no tactical"; '
          'var m = t.GetMethod("PlayerBudget", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static); var spec = Game.GunSpec.All.First(g => g.Name == "{gun}"); '
          'return ((float)m.Invoke(null, new object[] { spec, 15f })).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);')


def until_broken(owner_id, power, cap=4000):
    """Shots until every piece of the outfit is gone: the shot at which each slot broke and how many did no harm."""
    return MAIN + (
        f'var owner = project.Entities.FirstOrDefault(q => q.Id == {owner_id}); var hp = pl.ComponentHealth; var cl = pl.Entity.FindComponent<Game.ComponentClothing>(true); '
        'var slots = new[] { Game.ClothingSlot.Head, Game.ClothingSlot.Torso, Game.ClothingSlot.Legs, Game.ClothingSlot.Feet }; var broke = new System.Collections.Generic.Dictionary<string, int>(); '
        'int zero = 0, n = 0; '
        f'for (; n < {cap} && slots.Any(s => cl.GetClothes(s).Count > 0); n++) {{ hp.Health = 1f; var point = pl.ComponentBody.Position + new Engine.Vector3(0, 1f, 0); var dir = new Engine.Vector3(0, 0, 1); '
        f'var hits = new Game.ScShotHits(); hits.Add(Game.ScHitPart.Body, {power}f, point, dir); '
        'var a = new Game.ScSurvivalBalance.BulletAttack(pl.ComponentBody, owner, point, dir, hits.Total) { AttackSoundVolume = 0, Hits = hits }; '
        'Game.ScDamageIndicator.AttackBody(a); if (1f - hp.Health < 1e-6f) zero++; '
        'var names = new[] { "head", "torso", "legs", "feet" }; for (int k = 0; k < 4; k++) if (cl.GetClothes(slots[k]).Count == 0 && !broke.ContainsKey(names[k])) broke[names[k]] = n + 1; } hp.Health = 1f; '
        'return "shots " + n + " blocked " + zero + " broke " + string.Join(",", broke.OrderBy(p => p.Value).Select(p => p.Key + "@" + p.Value));')


def grenade_near(distance):
    """A real enemy HE grenade at rest <distance> blocks from the player; returns when it has gone off."""
    return MAIN + ('var g = project.FindSubsystem<Game.SubsystemScGrenades>(true); var p = pl.ComponentBody.Position; pl.ComponentHealth.Health = 1f; '
                   f'bool ok = g.TryThrowHostile(0, p + new Engine.Vector3({distance}f, 0.3f, 0), Engine.Vector3.Zero); return ok.ToString();')
# A flat open granite floor around the player: a grenade lies where it is put and nothing hides the player (terrain of a
# random new world otherwise rolls it away or blocks the blast).
FLAT = MAIN + ('var t = project.FindSubsystem<Game.SubsystemTerrain>(true); var p = pl.ComponentBody.Position; int x0 = (int)System.MathF.Floor(p.X), y0 = (int)System.MathF.Floor(p.Y), z0 = (int)System.MathF.Floor(p.Z); '
        'int stone = Game.BlocksManager.GetBlockIndex("GraniteBlock", true); for (int dx = -5; dx <= 12; dx++) for (int dz = -5; dz <= 5; dz++) { t.ChangeCell(x0 + dx, y0 - 1, z0 + dz, stone); for (int dy = 0; dy <= 5; dy++) t.ChangeCell(x0 + dx, y0 + dy, z0 + dz, 0); } '
        'pl.ComponentBody.Position = new Engine.Vector3(x0 + .5f, y0, z0 + .5f); return "flat";')
WEAR = MAIN + ('var cl = pl.Entity.FindComponent<Game.ComponentClothing>(true); var slots = new[] { Game.ClothingSlot.Head, Game.ClothingSlot.Torso, Game.ClothingSlot.Legs, Game.ClothingSlot.Feet }; '
               'int dmg = slots.SelectMany(s => cl.GetClothes(s)).Sum(v => Game.BlocksManager.Blocks[Game.Terrain.ExtractContents(v)].GetDamage(v)); '
               'int pieces = slots.Sum(s => cl.GetClothes(s).Count); return System.FormattableString.Invariant($"health {pl.ComponentHealth.Health:0.0000} wear {dmg} pieces {pieces}");')


def main(label, packages, power="2.2"):
    pkgs = [Path(p) for p in packages.split("+")]
    case_dir = RUNS / f"armor1205-{label}-{time.strftime('%Y%m%d-%H%M%S')}"; case_dir.mkdir(parents=True)
    R = {"case": case_dir.name, "power": float(power), "packages": {p.name: sha(p) for p in pkgs}, "rows": [], "data": {}}
    g = None
    def F(code, timeout=60): return g.func(code, timeout)
    try:
        g = m0.game("sp", case_dir, pkgs); R["engine"] = g.engine_info(); to_menu(g); F(MUTE)
        m0.enter_world(g); F(KEEP_ACTIVE); F(MUTE); F(STARTER_NONE); F(CLOSE_DIALOGS); F(EMPTY)
        R["data"]["names"] = F(NAMES); print("names:", R["data"]["names"], flush=True)
        pos = F(MAIN + 'var p = pl.ComponentBody.Position; return System.FormattableString.Invariant($"{p.X} {p.Y} {p.Z}");').split()
        owner = F(creature(float(pos[0]) + 40, float(pos[1]) + 3, float(pos[2]) + 40, "Cow")); R["data"]["owner"] = owner
        budget = F(BUDGET.replace("{gun}", "ak47")); awp = F(BUDGET.replace("{gun}", "awp")); R["data"]["budget"] = {"ak47": budget, "awp": awp}
        print(f"enemy budget against players: ak47 {budget}, awp {awp}", flush=True)
        if budget.replace(".", "", 1).isdigit(): power = budget
        for lv in (1, 21):
            F(level(lv)); time.sleep(1.5); fac = F(FACTORS); print(f"Lv{lv}: {fac}", flush=True); R["data"][f"factors{lv}"] = fac
            for name, items in OUTFITS.items():
                for cs in (["None", "Half", "Full"] if name in ("none", "diamond") else ["None"]):
                    o = F(outfit(items, cs)); time.sleep(.3)
                    r = F(shots(owner, power), 120)
                    row = {"level": lv, "outfit": name, "cs": cs, "set": o, "result": r}; R["rows"].append(row)
                    print(f"Lv{lv} {name:20s} cs={cs:5s} :: {r}", flush=True)
        # ---- Lv21: shots until the whole outfit is gone (rifle and AWP), then real enemy grenades against a diamond set
        F(level(21)); time.sleep(1.5)
        for name in ("iron", "diamond"):
            for gun, pw in (("ak47", power), ("awp", awp if awp.replace(".", "", 1).isdigit() else "5.5")):
                F(outfit(OUTFITS[name], "None")); time.sleep(.3)
                r = F(until_broken(owner, pw), 300); R["rows"].append({"level": 21, "outfit": name, "until": gun, "power": pw, "result": r})
                print(f"Lv21 {name} {gun} ({pw}) until broken :: {r}", flush=True)
        F(FLAT); time.sleep(1)
        for name in ("diamond", "none-7"):
            items, dist = (OUTFITS["diamond"], 3) if name == "diamond" else ([], 7)
            res = []
            for i in range(5):
                F(outfit(items, "None")); time.sleep(.3); before = F(WEAR)
                F(grenade_near(dist)); time.sleep(3.5); after = F(WEAR); res.append(f"{before} -> {after}")
                F(MAIN + 'pl.ComponentHealth.Health = 1f; return "refilled";')
            R["rows"].append({"level": 21, "outfit": name, "grenade": dist, "result": res})
            print(f"Lv21 {name} enemy HE at {dist} blocks :: " + " | ".join(res), flush=True)
    except Exception as e:
        R["failure"] = f"{type(e).__name__}: {e}"; print("FAILURE", R["failure"], flush=True)
    finally:
        if g is not None:
            try: g.close()
            except Exception: pass
        m0.RUNTIME_OWNER.release()
    RESULTS.mkdir(parents=True, exist_ok=True)
    out = RESULTS / f"armor1205-{label}.json"; out.write_text(json.dumps(R, ensure_ascii=False, indent=1), "utf-8")
    print(f"SUMMARY rows {len(R['rows'])} failure {R.get('failure')} {out}", flush=True)
    return 1 if R.get("failure") else 0


if __name__ == "__main__":
    sys.exit(main(*sys.argv[1:]))
