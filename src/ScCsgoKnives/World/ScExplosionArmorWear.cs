namespace Game;

/// <summary>2026-12-05 (players: worn armour does too little against the squads; the user chose that a CS explosion wears
/// vanilla and other mods' clothing half as fast). The engine absorbs min(power x protection, what the piece has left) and
/// wears the piece by absorbed / Sturdiness: while the native computation of a CS explosion (grenades and their fire, the
/// chicken's blast, the players' and the enemies' C4) runs, every finite piece the target wears counts with twice its
/// Sturdiness, so it absorbs as much as before and loses half the durability. Unbreakable pieces are left alone
/// (ScUnbreakableArmor); bullets and melee are unchanged.</summary>
public static class ScExplosionArmorWear {
    public const float SturdinessFactor = 2f;

    /// <summary><paramref name="native"/> run with the target's finite clothing at <see cref="SturdinessFactor"/> x Sturdiness.</summary>
    public static float Halved(Attackment attack, Func<float> native) {
        if (attack?.Target?.FindComponent<ComponentClothing>() is not { } clothing || !attack.EnableArmorProtection) return native();
        var changed = new HashSet<ClothingData>(ReferenceEqualityComparer.Instance);
        try {
            foreach (var slot in new[] { ClothingSlot.Head, ClothingSlot.Torso, ClothingSlot.Legs, ClothingSlot.Feet })
                foreach (int value in clothing.GetClothes(slot))
                    if (BlocksManager.Blocks[Terrain.ExtractContents(value)]?.GetClothingData(value) is { } data && float.IsFinite(data.Sturdiness) && data.Sturdiness > 0 && changed.Add(data))
                        data.Sturdiness *= SturdinessFactor;
            return native();
        }
        finally {
            foreach (var data in changed) data.Sturdiness /= SturdinessFactor;
        }
    }
}
