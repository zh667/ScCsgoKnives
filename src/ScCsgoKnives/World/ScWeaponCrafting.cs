namespace Game;

public static class ScWeaponCrafting {
    internal static Func<IInventory,string> RecoveryOwnerOverride; // headless transaction fixture
    public sealed record Entry(string Name, bool Knife, int Variant, int Level, int B, int M, int H, int O = 0, int Diamond = 0, int Germanium = 0) {
        public int Value => Knife ? Terrain.MakeBlockValue(BlocksManager.GetBlockIndex<ScKnifeBlock>(true), 0, Variant)
            : Terrain.MakeBlockValue(BlocksManager.GetBlockIndex<ScGunBlock>(true), 0, GunSpec.MakeData(Variant, 0));
        public Dictionary<int, int> Materials() {
            var result = new Dictionary<int, int>();
            int[] parts = [B, M, H, O];
            for (int i = 0; i < parts.Length; i++) if (parts[i] > 0) result.Add(ScWeaponMaterialBlock.Value(i), parts[i]);
            if (Diamond > 0) result.Add(Terrain.MakeBlockValue(BlocksManager.GetBlockIndex<DiamondChunkBlock>(true)), Diamond);
            if (Germanium > 0) result.Add(Terrain.MakeBlockValue(BlocksManager.GetBlockIndex<GermaniumChunkBlock>(true)), Germanium);
            return result;
        }
    }
    public static readonly Entry[] All = Build();
    /// <summary>The workbench's order (player suggestion 2026-12-04): the knives as before, then the guns by crafting level; guns
    /// of one level keep the catalogue order.</summary>
    public static readonly Entry[] WorkbenchOrder = [.. All.Where(e => e.Knife), .. All.Where(e => !e.Knife).OrderBy(e => e.Level)];
    public static Entry Find(int value) {
        int contents = Terrain.ExtractContents(value);
        bool knife = contents == BlocksManager.GetBlockIndex<ScKnifeBlock>(true);
        if (!knife && contents != BlocksManager.GetBlockIndex<ScGunBlock>(true)) return null;
        int variant = knife ? ScKnifeBlock.GetVariant(value) : ScGunBlock.GetVariant(value);
        return All.FirstOrDefault(e => e.Knife == knife && e.Variant == variant);
    }
    public static string Help(int value) {
        var e = Find(value);
        if (e is null) return "";
        string text = $"\n武器装配台 · 人物等级 {e.Level}\n{ScWeaponMaterialBlock.NameOf(ScWeaponMaterialBlock.Blank)} ×{e.B}";
        if (e.M > 0) text += $"，{ScWeaponMaterialBlock.NameOf(ScWeaponMaterialBlock.Mechanism)} ×{e.M}";
        text += $"，{ScWeaponMaterialBlock.NameOf(ScWeaponMaterialBlock.Grip)} ×{e.H}";
        if (e.O > 0) text += $"，{ScWeaponMaterialBlock.NameOf(ScWeaponMaterialBlock.Optics)} ×{e.O}";
        if (e.Diamond > 0) text += $"，钻石 ×{e.Diamond}";
        if (e.Germanium > 0) text += $"，锗 ×{e.Germanium}";
        return text + (e.Knife ? "。" : "。交付空枪，弹药另制。");
    }
    static Entry[] Build() {
        var entries = new List<Entry>();
        for (int v = 0; v < CsmcKnifeRig.KnifeCount; v++) {
            if (!ScMinimalEdition.KnifeAvailable(v)) continue;
            string name = CsmcKnifeRig.GetAssetName(v);
            bool collection = name is "karambit" or "butterfly";
            entries.Add(new(name, true, v, collection ? 3 : 1, 2, collection ? 1 : 0, 1, Diamond: collection ? 1 : 0));
        }
        for (int v = 0; v < GunSpec.All.Length; v++) {
            string n = GunSpec.All[v].Name;
            (int level, int b, int m, int o, int diamond, int germanium) = n switch {
                "glock18" or "hkp2000" or "p250" or "usp_silencer" => (2, 2, 1, 0, 0, 0),
                "fiveseven" or "tec9" or "cz75a" => (2, 2, 2, 0, 0, 0),
                "deagle" or "revolver" or "elite" or "mac10" or "mp9" or "mp7" or "ump45" or "mp5sd" or "mag7" or "xm1014" => (3, 3, 2, 0, 0, 0),
                "p90" or "bizon" or "galilar" or "famas" => (3, 4, 2, 0, 0, 0),
                "nova" or "sawedoff" => (2, 3, 1, 0, 0, 0),
                "ak47" or "m4a4" or "m4a1s" => (4, 4, 3, 0, 0, 0),
                "aug" or "sg556" => (4, 4, 3, 1, 0, 0),
                "ssg08" => (3, 3, 2, 1, 0, 0),
                "awp" => (5, 5, 3, 1, 1, 0),
                "scar20" or "g3sg1" => (6, 5, 4, 1, 1, 0),
                "m249" or "negev" => (6, 6, 4, 0, 1, 0),
                // The component/gate scaling below keeps Zeus an expensive late-game weapon.
                "taser" => (6, 6, 6, 0, 2, 4),
                _ => throw new InvalidOperationException("No survival recipe for " + n)
            };
            level = RequiredPlayerLevel(n);
            bool starter=n is "glock18" or "hkp2000" or "p250" or "usp_silencer";
            bool pump=n is "nova" or "sawedoff", earlySmg=n is "mac10" or "ump45";
            entries.Add(new(n, false, v, level, starter?3:(b * 3 + 1) / 2, starter||pump?1:earlySmg?2:(m * 3 + 1) / 2, starter||pump||earlySmg?1:2, o > 0 ? 2 : 0,
                n == "taser" ? 6 : diamond, n == "taser" ? 12 : germanium));
        }
        return entries.ToArray();
    }
    public static int RequiredPlayerLevel(string gun) => gun switch {
        "glock18" or "hkp2000" or "p250" or "usp_silencer" => 2,
        "nova" or "sawedoff" or "elite" => 3,
        "mac10" or "ump45" => 4,
        "fiveseven" or "tec9" or "cz75a" or "deagle" or "revolver" => 5,
        "mp9" or "mp7" or "mp5sd" or "bizon" or "mag7" => 6,
        "p90" or "xm1014" => 8,
        "galilar" or "famas" => 12,
        "ak47" or "m4a4" or "m4a1s" => 14,
        "aug" or "sg556" or "ssg08" => 16,
        "awp" or "m249" or "negev" => 18,
        "scar20" or "g3sg1" or "taser" => 20,
        _ => throw new ArgumentException("Unknown weapon",nameof(gun))
    };

    public static bool TryCraft(IInventory inventory, int result, IReadOnlyDictionary<int, int> materials) =>
        ScCraftBatch.TryCraft(inventory,result,materials,1);
}
