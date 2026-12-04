using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine;

namespace Game;

public static class CaseRegistry {
    static readonly Dictionary<int, CaseDefinition> s_byData = [];
    static bool s_loaded;
    static readonly object s_lock = new();
    /// <summary>The case block object the rewards were last resolved against (see <see cref="EnsureLoaded"/>).</summary>
    static Block s_resolvedAgainst;
    /// <summary>How many times the rewards were resolved (the self-test watches it).</summary>
    internal static int ReloadCount;

    public static IReadOnlyCollection<CaseDefinition> All {
        get { EnsureLoaded(); return s_byData.Values; }
    }

    /// <summary>1.6.0 (2026-12-04, player report: the case gave other mods' items and unknown blocks): entering a world
    /// rebuilds every block object and gives the mod blocks that world's saved numbers (SubsystemBlocksManager.Initialize →
    /// BlocksManager.InitializeBlocks), so reward values resolved at the main menu, or in another world, point at whatever holds
    /// those numbers here. The rewards are resolved again whenever the case block object is not the one they were resolved
    /// against (and on every world load, ScCsgoKnivesModLoader.OnProjectLoaded).</summary>
    public static void EnsureLoaded() {
        lock (s_lock) if (!s_loaded || !ResolvedForCurrentBlocks()) Reload();
    }

    public static void Reload() {
        lock (s_lock) ReloadCore();
    }

    static Block CaseBlockInstance() {
        int index = BlocksManager.GetBlockIndex<ScCaseBlock>(false);
        return index > 0 && index < BlocksManager.Blocks.Length ? BlocksManager.Blocks[index] : null;
    }

    static bool ResolvedForCurrentBlocks() => ReferenceEquals(CaseBlockInstance(), s_resolvedAgainst);

    static void ReloadCore() {
        s_loaded = true;
        s_resolvedAgainst = CaseBlockInstance();
        ReloadCount++;
        s_byData.Clear();
        JsonSerializerOptions options = new() {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));

        foreach (ContentInfo content in ContentManager.List("ScCsgoBox/Cases")) {
            if (!string.Equals(content.ContentSuffix, ".json", StringComparison.OrdinalIgnoreCase)) continue;
            try {
                Stream stream = content.Duplicate();
                stream.Position = 0;
                using StreamReader reader = new(stream, leaveOpen: true);
                CaseDefinition definition = JsonSerializer.Deserialize<CaseDefinition>(reader.ReadToEnd(), options);
                ValidateAndAdd(definition, content.AbsolutePath);
            }
            catch (Exception ex) {
                Log.Error($"[ScCsgoBox] Failed to load case '{content.AbsolutePath}': {ex}");
            }
        }

        if (s_byData.Count == 0) {
            Log.Warning("[ScCsgoBox] No valid case configuration was loaded; installing built-in fallback.");
            // 1.6.0: a fallback whose rewards cannot resolve either leaves no case at all, never an exception out of the
            // creative catalogue or a block's display name.
            try { ValidateAndAdd(CreateFallback(), "built-in fallback"); }
            catch (Exception ex) { Log.Warning($"[ScCsgoBox] No case available: {ex.Message}"); }
        }
        // 1.6.0 (user decision 2026-11-25): only CS and vanilla items. Other mods' integration files are no longer read, and
        // a case file reward whose block belongs to another mod is dropped (TryPrepareReward).
        int integrationRewards = 0;
        // 1.6.0: the CS weapons' own rewards (components, ammunition, throwables, painted and counter guns, guns), by tier.
        try { integrationRewards += CsCaseRewards.Append(s_byData.Values); }
        catch (Exception ex) { Log.Error($"[ScCsgoBox] CS case rewards unavailable: {ex}"); }
        Log.Information($"[ScCsgoBox] Loaded {s_byData.Count} case definition(s) with {integrationRewards} integration reward(s).");
    }

    public static CaseDefinition GetByData(int data) {
        EnsureLoaded();
        return s_byData.TryGetValue(data, out CaseDefinition definition) ? definition : null;
    }

    static void ValidateAndAdd(CaseDefinition definition, string source) {
        if (definition is null) throw new InvalidOperationException("Empty case definition.");
        if (definition.Data is < 0 or > 15) throw new InvalidOperationException("Case data must be in range 0..15.");
        if (s_byData.ContainsKey(definition.Data)) throw new InvalidOperationException($"Duplicate case data {definition.Data}.");
        if (string.IsNullOrWhiteSpace(definition.Id)) throw new InvalidOperationException("Case id is required.");
        if (string.IsNullOrWhiteSpace(definition.DisplayName)) definition.DisplayName = definition.Id;
        if (definition.CreatureDropChance is < 0 or > 1) throw new InvalidOperationException("Creature drop chance must be in range 0..1.");

        definition.KeyBlockIndex = BlocksManager.GetBlockIndex(definition.KeyBlock, true);
        definition.Rewards ??= [];
        definition.Rewards.RemoveAll(reward => !TryPrepareReward(reward, source));
        if (definition.Rewards.Count == 0) throw new InvalidOperationException("At least one valid reward is required.");

        double availableWeight = Enum.GetValues<CaseRarity>()
            .Where(r => definition.Rewards.Any(x => x.Rarity == r))
            .Sum(definition.Weights.Get);
        if (availableWeight <= 0) throw new InvalidOperationException("At least one populated rarity needs a positive weight.");
        s_byData.Add(definition.Data, definition);
    }

    static bool TryPrepareReward(RewardDefinition reward, string source) {
        try {
            if (reward is null || string.IsNullOrWhiteSpace(reward.Block)) return false;
            if (reward.Data is < 0 or > 1023 || reward.Count <= 0 || reward.Weight <= 0) return false;
            if (!string.IsNullOrWhiteSpace(reward.OwnerMod) && !reward.OwnerMod.StartsWith("zh667.ScCsgo", StringComparison.OrdinalIgnoreCase)) return false;
            if (reward.ClearData) reward.Data = 0;
            int blockIndex = ResolveBlockIndex(reward);
            if (!Allowed(BlocksManager.Blocks[blockIndex])) { Log.Warning($"[ScCsgoBox] Ignoring reward from another mod in '{source}': {reward.Block}."); return false; }
            reward.Value = Terrain.MakeBlockValue(blockIndex, 0, reward.Data);
            return true;
        }
        catch (Exception ex) {
            Log.Warning($"[ScCsgoBox] Ignoring invalid reward in '{source}': {ex.Message}");
            return false;
        }
    }

    /// <summary>A vanilla block or one of the CS family's.</summary>
    public static bool Allowed(Block block) {
        string assembly = block?.GetType().Assembly.GetName().Name ?? "";
        return block is not null && (block.GetType().Assembly == typeof(BlocksManager).Assembly || assembly.StartsWith("ScCsgo", StringComparison.Ordinal));
    }

    /// <summary>Whether a reward's value names, in the blocks loaded now, the block it was made from, and that block is vanilla or
    /// CS. Checked when a case is opened, so a stale or foreign value is neither drawn nor shown on the reel (2026-12-04).</summary>
    public static bool Resolves(RewardDefinition reward) {
        if (reward is null) return false;
        int contents = Terrain.ExtractContents(reward.GetItemValue());
        Block block = contents > 0 && contents < BlocksManager.Blocks.Length ? BlocksManager.Blocks[contents] : null;
        return block is not null && block.GetType().Name == reward.Block && Allowed(block);
    }

    static int LoadIntegrations(JsonSerializerOptions options) {
        int addedRewards = 0;
        foreach (ContentInfo content in ContentManager.List("ScCsgoBox/Integrations")) {
            if (!string.Equals(content.ContentSuffix, ".json", StringComparison.OrdinalIgnoreCase)) continue;
            try {
                Stream stream = content.Duplicate();
                stream.Position = 0;
                using StreamReader reader = new(stream, leaveOpen: true);
                CaseIntegrationDefinition integration = JsonSerializer.Deserialize<CaseIntegrationDefinition>(reader.ReadToEnd(), options);
                addedRewards += ApplyIntegration(integration, content.AbsolutePath);
            }
            catch (Exception ex) {
                Log.Error($"[ScCsgoBox] Failed to load integration '{content.AbsolutePath}': {ex}");
            }
        }
        return addedRewards;
    }

    static int ApplyIntegration(CaseIntegrationDefinition integration, string source) {
        if (integration is null) throw new InvalidOperationException("Empty integration definition.");
        if (string.IsNullOrWhiteSpace(integration.Id)) throw new InvalidOperationException("Integration id is required.");
        if (string.IsNullOrWhiteSpace(integration.TargetCase)) throw new InvalidOperationException("Integration targetCase is required.");

        string[] missingMods = (integration.RequiresMods ?? [])
            .Where(packageName => !IsModLoaded(packageName))
            .ToArray();
        if (missingMods.Length > 0) {
            Log.Information($"[ScCsgoBox] Integration '{integration.Id}' inactive; missing mod(s): {string.Join(", ", missingMods)}.");
            return 0;
        }

        CaseDefinition target = s_byData.Values.FirstOrDefault(definition =>
            string.Equals(definition.Id, integration.TargetCase, StringComparison.OrdinalIgnoreCase));
        if (target is null) throw new InvalidOperationException($"Target case '{integration.TargetCase}' was not found.");

        int added = 0;
        foreach (RewardDefinition reward in integration.Rewards ?? []) {
            if (!TryPrepareReward(reward, source)) continue;
            bool duplicate = target.Rewards.Any(existing =>
                existing.Value == reward.Value &&
                existing.Count == reward.Count &&
                existing.Rarity == reward.Rarity);
            if (duplicate) continue;
            target.Rewards.Add(reward);
            added++;
        }
        Log.Information($"[ScCsgoBox] Integration '{integration.Id}' active; added {added} reward(s) to '{target.Id}'.");
        return added;
    }

    static bool IsModLoaded(string packageName) =>
        !string.IsNullOrWhiteSpace(packageName) &&
        ModsManager.ModList.Any(mod => string.Equals(mod.modInfo?.PackageName, packageName, StringComparison.OrdinalIgnoreCase));

    static int ResolveBlockIndex(RewardDefinition reward) {
        if (string.IsNullOrWhiteSpace(reward.OwnerMod))
            return BlocksManager.GetBlockIndex(reward.Block, true);

        BlockAllocateData allocation = BlocksManager.BlocksAllocateData.FirstOrDefault(candidate =>
            candidate.Allocated &&
            string.Equals(candidate.Block?.GetType().Name, reward.Block, StringComparison.Ordinal) &&
            string.Equals(candidate.ModEntity?.modInfo?.PackageName, reward.OwnerMod, StringComparison.OrdinalIgnoreCase));
        if (allocation?.Block is null)
            throw new KeyNotFoundException($"Block <{reward.OwnerMod}:{reward.Block}> is not found.");
        int blockIndex = allocation.Block.BlockIndex;
        if (blockIndex < 0 || blockIndex >= BlocksManager.Blocks.Length)
            throw new InvalidOperationException($"Block <{reward.OwnerMod}:{reward.Block}> has invalid index {blockIndex}.");
        return blockIndex;
    }

    static CaseDefinition CreateFallback() => new() {
        Id = "fallback",
        Data = 0,
        DisplayName = "Survivor Case",
        CreatureDropChance = 0.06,
        Rewards = [
            new RewardDefinition { Rarity = CaseRarity.Common, Block = "CoalChunkBlock", Count = 4 },
            new RewardDefinition { Rarity = CaseRarity.Rare, Block = "IronMacheteBlock" },
            new RewardDefinition { Rarity = CaseRarity.Legendary, Block = "MusketBlock" }
        ]
    };
}
