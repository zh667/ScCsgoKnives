using Engine;
using Engine.Graphics;
using System.Xml.Linq;

namespace Game;

public class ScCsgoKnivesModLoader : ModLoader {
    /// <summary>
    /// The version modinfo.json declares, so the log line cannot drift from the
    /// package the way a hardcoded string did -- 0.8.1 shipped announcing itself
    /// as 0.7.0, which made it look like the wrong build was installed.
    /// </summary>
    string ModVersion => Entity?.modInfo?.Version ?? "unknown";

    public override void __ModInitialize() {
        ScAgentVoice.ResetProvider();
        ScDeathmatchSettings.ResetProvider();
        ModsManager.RegisterHook("UpdateInput", this);
        ModsManager.RegisterHook("InventorySlotWidgetMeasureOverride", this);
        ModsManager.RegisterHook("OnCreatureDied", this);
        // 1.6.0 (feedback-1124-170 D16/D18): the merged survivor case's sources.
        ModsManager.RegisterHook("OnLevelUpdate", this);
        ModsManager.RegisterHook("OnMinerDig", this);
        ModsManager.RegisterHook("OnBlockDug", this);
        ScHitSounds.Initialize(); // current-direction-20260929: projectile protection feedback
        ModsManager.RegisterHook("DeadBeforeDrops", this); // current-direction-20260929: a player's protection ends with a dropping death
        ModsManager.RegisterHook("OnProjectLoaded", this);
        ModsManager.RegisterHook("ProjectXmlLoad", this);
        ModsManager.RegisterHook("OnProjectXmlSaved", this);
        ModsManager.RegisterHook("OnLoadingFinished", this);
        ModsManager.RegisterHook("OnProjectDisposed", this);
        ModsManager.RegisterHook("OnPlayerSpawned", this);
        ModsManager.RegisterHook("BeforeWidgetUpdate", this);
        ModsManager.RegisterHook("AfterWidgetUpdate", this);
        ModsManager.RegisterHook("ChaseBehaviorScoreTarget", this);
        ModsManager.RegisterHook("UpdateChaseBehaviorChasing", this);
        ModsManager.RegisterHook("HandleMoveInventoryItem", this);
        ModsManager.RegisterHook("HandleInventoryDragMove", this);
        ModsManager.RegisterHook("UpdatePlayerInputDrop", this);
        ModsManager.RegisterHook("OnPlayerInputHit", this);
        ModsManager.RegisterHook("UpdatePlayerInputDig", this);
        ModsManager.RegisterHook("UpdatePlayerInputAim", this);
        ModsManager.RegisterHook("OnPlayerInputInteract", this); // world interaction wins over a gun's right-click mode
        ModsManager.RegisterHook("RecalculateCameraProjection", this);
        ModsManager.RegisterHook("OnFirstPersonModelDrawing", this);
        ModsManager.RegisterHook("OnIDrawableAdded", this);
        ModsManager.RegisterHook("IsCrosshairVisible", this);   // hooks only fire for loaders that registered them (0.15.9 forgot this)
        ModsManager.RegisterHook("OnModelCalculateBones", this); // third person: pose the human's arms around the mod weapon
        ModsManager.RegisterHook("OnModelDrawExtra", this);     // third person: draw the real-scale weapon instead of vanilla's block
        ModsManager.RegisterHook("OnPickableDraw", this);
        ModsManager.RegisterHook("OnScreenEntered", this);
        ModsManager.RegisterHook("ProcessAttackment", this);
        ModsManager.RegisterHook("OnChaseBehaviorAttacked", this);
        // current-direction-20260929 §6: multiplayer. Standalone on the original engine (nothing else happens); on the
        // 1.9.3.2_MP engine the separate adapter is loaded after its engine contract checked out.
        ScNet.RegisterCore();
        ScNet.Initialize(Entity);
    }
    public override void OnScreenEntered(Screen screen, object[] parameters) {
        // 2026-10-01 memory round: the first main menu comes after every mod's loading actions; only then are the engine's
        // copies of the CS packages replaced by re-readable sources (ScLazyContent).
        if (screen is MainMenuScreen) { ScLazyContent.Install(); ScAgentsPackageHint.OnMainMenu(); }
        // The engine appends mod categories lazily; retry when a screen opens so
        // the creative tab order is correct even when OnLoadingFinished ran
        // before the category list was finalized.
        PlaceCreativeCategoryAfterWeapons();
        // CreativeInventoryWidget takes a private copy of the category list in
        // its constructor.  Reordering BlocksManager alone therefore has no
        // effect on the tabs already visible on screen; patch every descendant
        // widget after the screen has been built.
        PlaceCreativeWidgets(screen);
        ScWeaponHelpScreen.AfterEnter(screen);
    }

    /// <summary>Adds the mod's settings entry to the game's own Settings screen, which the pause menu opens on
    /// every platform. That is the whole mobile settings route: no file to edit, and the entry cannot be hidden
    /// by switching the combat buttons off.</summary>
    public static void OpenSettings() { EnsureScreens(); ScreensManager.SwitchScreen(ScGunSettingsScreen.ScreenName); }

    public override void OnPickableDraw(Pickable pickable, SubsystemPickables subsystemPickables, Camera camera,
        int drawOrder, ref bool shouldDrawBlock, ref float drawBlockSize, ref Color drawBlockColor) {
        if (shouldDrawBlock && ScGunDropRenderer.Draw(pickable, subsystemPickables, drawBlockColor)) shouldDrawBlock = false;
        else if(shouldDrawBlock)drawBlockSize=ScGunDropRenderer.OtherSize(pickable.Value,drawBlockSize);
    }

    /// <summary>Registers the mod's screens once. ScreensManager.AddScreen throws on a duplicate name.</summary>
    static void EnsureScreens() {
        if (!ScreensManager.m_screens.ContainsKey(ScGunBindingsScreen.ScreenName)) ScreensManager.AddScreen(ScGunBindingsScreen.ScreenName, new ScGunBindingsScreen());
        if (!ScreensManager.m_screens.ContainsKey(ScGunSettingsScreen.ScreenName)) ScreensManager.AddScreen(ScGunSettingsScreen.ScreenName, new ScGunSettingsScreen());
        if (!ScreensManager.m_screens.ContainsKey(ScGunLayoutScreen.ScreenName)) ScreensManager.AddScreen(ScGunLayoutScreen.ScreenName, new ScGunLayoutScreen());
    }

    static void PlaceCreativeCategoryAfterWeapons() => ScCreativeCategoryOrder.Global();
    static void PlaceCreativeWidgets(Widget root) => ScCreativeCategoryOrder.WidgetTree(root);

    public override void ProjectXmlLoad(XElement project, WorldInfo world, ContainerWidget widget) {
        try { ScRequiredResources.Validate(); }
        catch(Exception e) {
            var subs=project.Element("Subsystems");
            if(subs is not null && !subs.Elements("Values").Any(v=>(string)v.Attribute("Name")=="ScGunBlockBehavior"))
                subs.Add(new XElement("Values",new XAttribute("Name","ScGunBlockBehavior")));
            ScGunSaveGuard.Refuse(project,"资源前置包缺失或不匹配，拒绝载入："+e.Message);return;
        }
        // world-tree-gun-registry-20261107: the tree's registry goes into this world's gun group before anything reads it
        // (a world saved without CS gets its records back the same way, gun-record-mirror-20261106).
        try { if (ScGunTree.Enabled) ScGunTree.BeforeLoad(project, world); else ScGunRecordMirror.BeforeLoad(project, world); }
        catch (Exception e) {
            var subs=project.Element("Subsystems");
            if(subs is not null && !subs.Elements("Values").Any(v=>(string)v.Attribute("Name")=="ScGunBlockBehavior"))
                subs.Add(new XElement("Values",new XAttribute("Name","ScGunBlockBehavior")));
            ScGunSaveGuard.Refuse(project, e.Message); return;
        }
        ScFirstCraftMirror.BeforeLoad(project, world); // feedback-1124-170 D26: a ledger lost while CS was absent
        ScFirstCraftMirror.MergeTreeLevels(project, world); // 1.6.0: rewarded levels shared by the world tree
        if (!ScGunSaveGuard.BeforeLoad(project)) return;
        ScGun0282Migration.BeforeLoad(project, world);
        // A world saved with an older record schema is about to be converted to one older builds cannot read.
        // Back it up first, and refuse the load rather than upgrade without a way back.
        try {
            string schemaBackup = ScGunSchemaUpgrade.BeforeLoad(project, world);
            ScGunTravel.BeforeLoad(project,world);
            string integrityBackup = ScGunLoadIntegrity.BeforeLoad(project, world, schemaBackup);
            ScGunSchemaUpgrade.BeforeReleaseLoad(project, world, schemaBackup ?? integrityBackup);
        }
        catch (Exception e) {
            // A freshly-created Ghoul subworld has no gun subsystem XML yet; the guard still needs
            // an error field that Subsystem.Load can see (hook exceptions alone are swallowed).
            var subs=project.Element("Subsystems");
            if(subs is not null && !subs.Elements("Values").Any(v=>(string)v.Attribute("Name")=="ScGunBlockBehavior"))
                subs.Add(new XElement("Values",new XAttribute("Name","ScGunBlockBehavior")));
            ScGunSaveGuard.Refuse(project, "枪械备份或跨世界记录校验失败：" + e.Message);
        }
    }

    public override void RecalculateCameraProjection(Camera camera, ref Matrix projectionMatrix) {
        var player = camera.GameWidget?.PlayerData?.ComponentPlayer;
        var guns = player?.Project?.FindSubsystem<SubsystemScGunBlockBehavior>(false);
        float zoom = guns?.ScopeMagnification(player) ?? 1f;
        projectionMatrix = ScScopeCamera.ZoomProjection(projectionMatrix, zoom);
    }
    // The real engine calls ProjectXmlSave on an EMPTY XElement, before ProjectData.Save.
    // This later hook receives the complete frozen save and may run off the game thread.
    // The copy of the gun records is taken after the travel packet so it holds the group exactly as it is written.
    public override void OnProjectXmlSaved(XElement project) {
        ScGunTravel.CaptureSaved(project);
        ScGunRecordMirror.CaptureSaved(project);
        ScFirstCraftMirror.CaptureSaved(project);
        ScFirstCraftMirror.CaptureTreeLevels(project);
    }

    /// <summary>Third person (M3): after vanilla animates a human holding a mod weapon, both hands are re-posed
    /// around the weapon's CS2 grip points; vanilla's in-hand block draw is replaced by the baked weapon.</summary>
    public override void OnModelCalculateBones(ComponentModel componentModel, Camera camera, out bool skip) {
        skip = false; // vanilla still composes the absolute matrices; only the two hand bones were rewritten
        if (componentModel is not ComponentHumanModel human) return;
        try { ScThirdPerson.Pose(human, Time.FrameDuration); }
        catch (Exception e) { KnifeDiagnostics.WarnOnce("third-person-pose", "third person pose: " + e); }
    }
    public override void OnModelDrawExtra(ComponentModel componentModel, Camera camera, out bool skip) {
        skip = false;
        if (componentModel is not ComponentHumanModel human) return;
        try { skip = ScThirdPerson.Draw(human, camera); }
        catch (Exception e) { KnifeDiagnostics.WarnOnce("third-person-draw", "third person draw: " + e); }
    }

    Screen m_assemblyClickScreen;
    int m_assemblyClickValue;
    public override void BeforeWidgetUpdate(Widget widget) {
        if (!s_loadingFinished && widget is MainMenuScreen) FinishSkippedLoading();
        if (widget is CreativeInventoryPanel panel) ScCreativeCategoryOrder.Inventory(panel.m_creativeInventoryWidget);
        else if (widget is CreativeInventoryWidget inventory) ScCreativeCategoryOrder.Inventory(inventory);
        if (widget is Screen) PlaceCreativeCategoryAfterWeapons();
        if (widget is Screen) ScPresentationSound.Tick();
        if (widget is Screen && GameManager.Project is {} project) {
            var players = project.FindSubsystem<SubsystemPlayers>(false);
            var guns = project.FindSubsystem<SubsystemScGunBlockBehavior>(false);
            if (players is not null && guns is not null)
                foreach (var player in players.ComponentPlayers) {
                    if(widget is GameScreen)guns.PresentationTick(player);
                    if (!ScGunBindings.Available(player)) guns.SuspendScope(player);
                }
        }
        if (widget is Screen screen && ScRecipaediaBrowser.Selection(widget, out var recipes, out int value)) {
            m_assemblyClickScreen = null;
            if (recipes.IsClicked
                && (ScWeaponCrafting.Find(value) is not null || ScComponentCrafting.Find(value) is not null || ScWorkbenchExtension.IsRecipe(value) || ScGunSkinTemplateBlock.IsTemplate(value) || ScGunCounterTemplateBlock.IsTemplate(value))) {
                m_assemblyClickScreen = screen; m_assemblyClickValue = value;
                // Consume this CS-specific click before either browser opens its generic recipe
                // page. RecipaediaEX's generic page assumes at least one grid recipe exists.
                foreach (var clickable in recipes.AllChildren.OfType<ClickableWidget>()) clickable.IsClicked = false;
            }
        }
    }
    public override void AfterWidgetUpdate(Widget widget) {
        if (widget is not Screen screen || !ScRecipaediaBrowser.Selection(widget, out var recipes, out int value)) return;
        if (ScWeaponCrafting.Find(value) is not null || ScComponentCrafting.Find(value) is not null || ScWorkbenchExtension.IsRecipe(value) || ScGunSkinTemplateBlock.IsTemplate(value) || ScGunCounterTemplateBlock.IsTemplate(value)) {
            recipes.Text = "装配配方";
            recipes.IsEnabled = true;
        }
        // Vanilla temporarily disables an empty nine-grid recipe button and
        // UpdateCeases clears its click. Capture before that happens; navigate
        // after the vanilla update, without replacing the shared help screen.
        if (m_assemblyClickScreen == screen) {
            m_assemblyClickScreen = null;
            if (ScreensManager.CurrentScreen == screen) {
                // A gun opens on its attribute card, which links to the recipe; a knife goes straight to the recipe.
                bool gun = Terrain.ExtractContents(m_assemblyClickValue) == BlocksManager.GetBlockIndex<ScGunBlock>(true)
                    || ScGunSkinTemplateBlock.IsTemplate(m_assemblyClickValue) || ScGunCounterTemplateBlock.IsTemplate(m_assemblyClickValue);
                ScWeaponHelpScreen.Open(gun, m_assemblyClickValue);
            }
        }
    }

    public override bool OnPlayerSpawned(PlayerData.SpawnMode spawnMode, ComponentPlayer player, Vector3 position) {
        if (player is null) return false;
        var project = player.Project;
        // A world set up for a mode (deathmatch-addon): no starting gift there; and while the mode's package is absent the
        // player is told the world is dormant (the data stays as saved).
        if (ScWorldModes.Dedicated(project)) {
            if (ScNet.IsLocal(player)) foreach (var dormant in ScWorldModes.Dormant(project))
                try { player.ComponentGui?.DisplaySmallMessage(ScWorldModes.DormantNotice(dormant), Color.White, true, false); } catch (Exception e) { KnifeDiagnostics.WarnOnce("world-mode-notice", e.Message); }
            return false;
        }
        project.FindSubsystem<SubsystemScStarterEquipment>(true).TryGrant(
            project.FindSubsystem<SubsystemGameInfo>(true).WorldSettings.GameMode, spawnMode,
            player.PlayerData.PlayerIndex, player.PlayerData.SpawnsCount, player.ComponentMiner.Inventory,
            (value, count) => project.FindSubsystem<SubsystemPickables>(true).AddPickable(value, count, position + Vector3.UnitY * .5f, null, null));
        return false;
    }

    public override void ChaseBehaviorScoreTarget(ComponentChaseBehavior chase, ComponentCreature target, ref float score) =>
        chase.Project.FindSubsystem<SubsystemScGrenades>()?.ScoreTarget(chase, target, ref score);
    public override void UpdateChaseBehaviorChasing(ComponentChaseBehavior chase) =>
        chase.Project.FindSubsystem<SubsystemScGrenades>()?.ApplyChaseOcclusion(chase);

    public override void InventorySlotWidgetMeasureOverride(InventorySlotWidget widget, Vector2 available) => ScInventoryWear.Update(widget);
    public override void OnProjectLoaded(GameEntitySystem.Project project){SubsystemScChicken.RegisterSpawn(project);
        // 2026-12-04: the case rewards are resolved against this world's block numbers (see CaseRegistry.EnsureLoaded).
        try{CaseRegistry.Reload();}catch(Exception e){Log.Error("[ScCsgoBox] case rewards for this world failed: "+e);}
        ScMemoryReport.Log("world");}
    public override void OnCreatureDied(ComponentHealth health,Injury injury,ref int experienceOrbDrop,ref bool calculateInKill){
        health.Entity.FindComponent<ComponentScChicken>()?.Died(injury);
        CaseAcquisition.CreatureDied(health,injury);
    }
    public override void OnLevelUpdate(ComponentLevel componentLevel)=>CaseAcquisition.LevelUpdate(componentLevel);
    public override void OnMinerDig(ComponentMiner componentMiner,TerrainRaycastResult raycastResult,ref float digProgress,out bool digged){
        digged=false;CaseAcquisition.MinerDig(componentMiner,raycastResult,digProgress);
    }
    public override void OnBlockDug(ComponentMiner componentMiner,BlockPlacementData digValue,int cellValue,ref int durabilityReduction,ref bool mute,ref int playerDataDugAdd)
        =>CaseAcquisition.BlockDug(componentMiner,cellValue);
    /// <summary>The world's own death rule decides: a death that drops the inventory ends the player's CS protection; a
    /// world or mod that keeps the inventory (dropAllItems false when CS is asked) keeps it too.</summary>
    public override void DeadBeforeDrops(ComponentHealth componentHealth,ref KillParticleSystem killParticleSystem,ref bool dropAllItems) {
        if(componentHealth?.Entity.FindComponent<ComponentPlayer>() is {} player)
            componentHealth.Project.FindSubsystem<SubsystemScArmor>(false)?.PlayerDied(player,dropAllItems);
    }

    public override void UpdateInput(ComponentInput input, WidgetInput widgets) {
        ScAgentVoice.FilterInput?.Invoke(input);
        if(SubsystemScChicken.HandleFollow(input,widgets))return;
        var player = input.m_componentPlayer;
        if (player is null || !ScC4Block.IsValue(player.ComponentMiner.ActiveBlockValue)
            || !ScGunBindings.KeyboardDown(player, ScGunFunctions.Plant)) return;
        // Consume only the native keyboard action sharing the planting key.
        string key = ScGunBindings.Get(ScGunFunctions.Plant);
        if (SettingsManager.GetKeyboardMapping("ToggleInventory", false)?.ToString() == key) input.m_playerInput.ToggleInventory = false;
        if (SettingsManager.GetKeyboardMapping("EditItem", false)?.ToString() == key) input.m_playerInput.EditItem = false;
    }

    public override void OnPlayerInputHit(ComponentPlayer player, ref bool operated, ref double interval, ref float range, bool skipped, out bool skipVanilla) {
        bool knife = SubsystemScKnifeBlockBehavior.HoldingKnife(player);
        skipVanilla = knife || ScC4Block.IsValue(player.ComponentMiner.ActiveBlockValue) || SubsystemScGrenades.Holding(player) || Terrain.ExtractContents(player.ComponentMiner.ActiveBlockValue) == BlocksManager.GetBlockIndex<ScGunBlock>(true);
        if (Terrain.ExtractContents(player.ComponentMiner.ActiveBlockValue) == BlocksManager.GetBlockIndex<ScGunBlock>(true)) range = 0f;
        if (SubsystemScGrenades.Holding(player) && !operated && !skipped) {
            player.Project.FindSubsystem<SubsystemScGrenades>(true).RequestThrow(player, !ScMobileControls.UsesTouchInput(player) && player.ComponentInput.PlayerInput.Aim.HasValue); operated = true;
        }
        if (knife && ScNet.IsRemoteClient) ScNet.Trace($"knife hit input operated={operated} skipped={skipped}");
        if (knife && !operated && !skipped) {
            player.Project.FindSubsystem<SubsystemScKnifeBlockBehavior>(true).RequestAttack(player, !ScMobileControls.UsesTouchInput(player) && player.ComponentInput.PlayerInput.Aim.HasValue);
            operated = true;
        }
    }
    public override void UpdatePlayerInputDig(ComponentPlayer player, bool digging, ref bool operated, ref double interval, bool skipped, out bool skipVanilla) {
        bool knife = SubsystemScKnifeBlockBehavior.HoldingKnife(player);
        skipVanilla = knife || ScC4Block.IsValue(player.ComponentMiner.ActiveBlockValue) || SubsystemScGrenades.Holding(player) || Terrain.ExtractContents(player.ComponentMiner.ActiveBlockValue) == BlocksManager.GetBlockIndex<ScGunBlock>(true);
        if (SubsystemScGrenades.Holding(player) && digging && ScNet.IsRemoteClient) ScNet.Trace($"grenade dig input operated={operated} skipped={skipped}");
        if (SubsystemScGrenades.Holding(player) && digging && !operated && !skipped) {
            player.Project.FindSubsystem<SubsystemScGrenades>(true).RequestThrow(player, !ScMobileControls.UsesTouchInput(player) && player.ComponentInput.PlayerInput.Aim.HasValue); operated = true;
        }
        if (knife && digging && !operated && !skipped) {
            player.Project.FindSubsystem<SubsystemScKnifeBlockBehavior>(true).RequestAttack(player, !ScMobileControls.UsesTouchInput(player) && player.ComponentInput.PlayerInput.Aim.HasValue);
            operated = true;
        }
    }
    public override void OnPlayerInputInteract(ComponentPlayer player, ref bool operated, ref double interval, ref int priorityUse, ref int priorityInteract, ref int priorityPlace) {
        if (player?.ComponentMiner is null) return;
        bool weapon = Terrain.ExtractContents(player.ComponentMiner.ActiveBlockValue) == BlocksManager.GetBlockIndex<ScGunBlock>(true)
            || SubsystemScKnifeBlockBehavior.HoldingKnife(player);
        if (!weapon) return;
        // priorityInteract is the engine's own decision for the block/object under the crosshair; if it (or the
        // held item's use/place) is non-zero the engine handles this press, so the gun must stand down.
        bool interactive = priorityInteract > 0 || priorityUse > 0 || priorityPlace > 0;
        player.Project?.FindSubsystem<SubsystemScGunBlockBehavior>(false)?.NoteWorldInteract(player, interactive);
    }
    public override void UpdatePlayerInputAim(ComponentPlayer player, bool aiming, ref bool operated, ref float interval, bool skipped, out bool skipVanilla) {
        skipVanilla = SubsystemScKnifeBlockBehavior.HoldingKnife(player) || SubsystemScGrenades.Holding(player);
        if (ScC4Block.IsValue(player.ComponentMiner.ActiveBlockValue)) { skipVanilla = true; player.m_aim = null; player.m_aimStartTime = null; return; }
        bool holdingGun = Terrain.ExtractContents(player.ComponentMiner.ActiveBlockValue) == BlocksManager.GetBlockIndex<ScGunBlock>(true);
        if (!ScMobileControls.UsesTouchInput(player)) {
            // PC guns: the scope / burst / silencer key acts on the press edge, once per press, with no vanilla aim
            // cooldown (1.4 s survival, 0.1 s creative) and no wait for the release. The button is tracked whatever
            // the item, so a button already held when a gun is drawn does not fire the action on the draw.
            SubsystemScGunBlockBehavior guns = null;
            try { guns = player.Project?.FindSubsystem<SubsystemScGunBlockBehavior>(false); } catch (NullReferenceException) { } // a bare test player has no entity
            bool acted = guns is not null && guns.AimPressed(player, aiming, holdingGun && !skipped);
            if (holdingGun) { skipVanilla = true; player.m_aim = null; player.m_aimStartTime = null; if (acted) operated = true; return; }
        }
        if (ScMobileControls.UsesTouchInput(player)) {
            // Touch Hold emits Dig and Aim together. Only explicit buttons select
            // secondary actions; leave Dig available for the primary action.
            skipVanilla |= Terrain.ExtractContents(player.ComponentMiner.ActiveBlockValue) == BlocksManager.GetBlockIndex<ScGunBlock>(true);
            if (skipVanilla) { player.m_aim = null; player.m_aimStartTime = null; }
            return;
        }
        if (SubsystemScGrenades.Holding(player) && aiming && !operated && !skipped) {
            player.Project.FindSubsystem<SubsystemScGrenades>(true).RequestThrow(player, true); operated = true;
        }
        if (skipVanilla && aiming && !operated && !skipped && !SubsystemScGunBlockBehavior.WorldInteractionAhead(player)) {
            player.Project.FindSubsystem<SubsystemScKnifeBlockBehavior>(true).RequestAttack(player, true); operated = true;
        }
    }
    public override void ProcessAttackment(Attackment attackment) {
        if (ScFactions.Spare(attackment)) return;   // a player's other weapons never hurt a recruited ally either
        ScElectricStun.FilterAttack(attackment);
        // current-direction-20260929 §3: CS protection against the ordinary physical attacks of other creatures and mods.
        SubsystemScArmor.BeforeNative(attackment);
    }
    public override void OnChaseBehaviorAttacked(ComponentChaseBehavior behavior,float before,ref float chaseTime,ref bool hitBody,ref bool playAttackSound) {
        if(ScElectricStun.Active(behavior.Entity)){hitBody=false;playAttackSound=false;}
    }


    public override void HandleMoveInventoryItem(InventorySlotWidget widget, IInventory source, int sourceSlot, IInventory target, int targetSlot, ref int count, out bool moved) {
        ScInventoryTransaction.Changed(source); ScInventoryTransaction.Changed(target); moved = false;
    }
    public override void HandleInventoryDragMove(InventorySlotWidget widget, IInventory source, int sourceSlot, IInventory target, int targetSlot, bool skipped, out bool skip) {
        ScInventoryTransaction.Changed(source); ScInventoryTransaction.Changed(target); skip = false;
    }
    public override void OnPlayerInputDrop(ComponentPlayer player, bool skipped, out bool skipVanilla) {
        ScInventoryTransaction.Changed(player.ComponentMiner.Inventory); skipVanilla = false;
    }

    public override void OnProjectDisposed() { ScNetGuns.WorldClosed(); ScNetSlots.Clear(); ScNetPresentation.Clear(); ScPresentationSound.ReleaseAll("world exit"); CsmcFirstPersonRenderer.ClearScopes(); ScLinFirstPersonCompatibility.Clear(); ScElectricStun.Clear(); ScWeaponTouchPanel.DisposeAll(); KnifeAnimationController.ClearSession(); ScRigidBuffers.Clear(); ScResourceCaches.ClearAll(); ScGunVisualMaterial.Clear(); ScMemoryReport.Log("exit"); }

    /// <summary>feedback-1120-160: set when the game calls this loader's OnLoadingFinished. The loading screen calls every
    /// mod's OnLoadingFinished in one loop with no guard per mod: Neorxna 1.4.3 (built for API 1.9.4) throws there on API
    /// 1.9.3.1 and ends the loop, so the CS family's own loading (the workbench recipes, settings, screens) never ran.</summary>
    static bool s_loadingFinished;
    /// <summary>At the first main-menu frame, when the game never called the CS family's OnLoadingFinished: call it on every
    /// loader of the CS packages from this one on (the loop stopped before all of them; none after this core can have run),
    /// then their deferred actions, each guarded, as the loading screen would have done.</summary>
    void FinishSkippedLoading() {
        s_loadingFinished = true;
        var mods = ModsManager.ModList; int start = mods?.IndexOf(Entity) ?? -1;
        if (start < 0) return;
        var actions = new List<Action>(); var names = new List<string>();
        foreach (var mod in mods.Skip(start).Where(m => m.modInfo?.PackageName?.StartsWith("zh667.ScCsgo", StringComparison.Ordinal) == true).ToList())
            // (one loader per package on 1.9.3.1; a list where an engine keeps several)
            foreach (var loader in (object)mod.Loader is IEnumerable<ModLoader> several ? several.ToList() : (object)mod.Loader is ModLoader one ? [one] : new List<ModLoader>()) {
                try { loader.OnLoadingFinished(actions); names.Add(loader.GetType().Name); }
                catch (Exception e) { Log.Error($"[ScCsgoKnives] {loader.GetType().Name}.OnLoadingFinished at the main menu failed: {e}"); }
            }
        int done = 0;
        foreach (var action in actions) {
            try { action(); done++; }
            catch (Exception e) { Log.Error("[ScCsgoKnives] a deferred loading action at the main menu failed: " + e); }
        }
        Log.Warning($"[ScCsgoKnives] the game never called the CS packages' OnLoadingFinished (an earlier mod threw there and ended the loading loop, see the error above); finished at the main menu: {string.Join(", ", names)}; deferred actions {done}/{actions.Count}");
    }
    /// <summary>The game's mod settings page changed one of this package's items (1.6.0: the enemy-C4 alert switch).</summary>
    public override void OnModSettingChanged(string[] idPath, object value) => ScBombAlertSetting.Changed(idPath);
    public override void OnLoadingFinished(List<Action> actions) {
        s_loadingFinished = true;
        // Register all base CS supplies in the same workshop catalogue used by
        // the optional tactical extension. This is deferred until blocks have
        // their world indices, so help pages and material values are stable.
        actions?.Add(ScWorkbenchExtension.RegisterBaseRecipes);
        // Neorxna's recipe cards ask a provider list, not the block (feedback-1120-160 #1); after the recipes exist.
        actions?.Add(ScNeorxnaRecipes.Register);
        // The merged survivor case (feedback-1124-170): case files, other mods' integration files, then the CS rewards.
        CaseRegistry.Reload();
        actions?.Add(CaseRegistry.Reload);
        ScControllerFeedback.Initialize();
        actions?.Add(ScControllerFeedback.Initialize);
        ScEnchantmentCompatibility.Initialize();
        ScResourcePolicy.LoadEdition();
        // Local interface settings: touch buttons, kill feedback and the gun crosshair. Never world data.
        ScUiSettings.Load();
        EnsureScreens();
        PlaceCreativeCategoryAfterWeapons();
        // Some API builds finish registering built-in categories one tick
        // after this callback. Run once more after the loader's deferred work.
        actions?.Add(PlaceCreativeCategoryAfterWeapons);
        int index = BlocksManager.GetBlockIndex<ScKnifeBlock>(true);
        int[] values = BlocksManager.Blocks[index].GetCreativeValues().ToArray();
        int gunIndex = BlocksManager.GetBlockIndex<ScGunBlock>(true);
        int counterIndex = BlocksManager.GetBlockIndex<ScGunCounterTemplateBlock>(true);
        int c4Index = BlocksManager.GetBlockIndex<ScC4Block>(true);
        Log.Information($"[ScCsgoKnives] {ModVersion} initialized. block={index}, knives={CsmcKnifeRig.KnifeCount}, creativeValues={values.Length}, gunBlock={gunIndex}, counterTemplateBlock={counterIndex}, guns={GunSpec.All.Length}.");

        // Every creative item must survive the round trip through the block
        // value and land on its own asset. A stale variant clamp left over from
        // the three-knife build silently mapped everything past the butterfly
        // onto the butterfly's model and animations, and only the inventory
        // icon gave it away.
        for (int variant = 0; variant < CsmcKnifeRig.KnifeCount; variant++) {
            int value = Terrain.MakeBlockValue(index, 0, variant);
            int roundTrip = ScKnifeBlock.GetVariant(value);
            string expected = CsmcKnifeRig.GetAssetName(variant);
            string actual = CsmcKnifeRig.GetAssetName(roundTrip);
            if (roundTrip != variant || actual != expected) {
                Log.Error($"[ScCsgoKnives] variant {variant} ({expected}) round-trips to {roundTrip} ({actual}); knives will share the wrong model.");
            }
        }

    }

    /// <summary>The vanilla crosshair is a fixed-size quad 50 units ahead, so it grows with the scope's FOV; the scope draws its own.</summary>
    public override void IsCrosshairVisible(ComponentAimingSights componentAimingSights, ref bool isVisible) {
        // Zoomed on the AUG / SG 553 the reticle is the scope's own dot, so the
        // vanilla crosshair goes too (it grew with the FOV in 0.20.0's video).
        if (CsmcFirstPersonRenderer.ScopeActiveFor(componentAimingSights?.m_componentPlayer)) { isVisible = false; return; }
        // While the mod draws its own gun crosshair, vanilla's is suppressed so there is exactly one layer.
        // With an empty hand, a knife, a grenade or any vanilla tool this hook changes nothing at all.
        var player = componentAimingSights?.m_componentPlayer;
        if (ScGunCrosshair.HideForSniper(player)) { isVisible = false; return; }
        if (player is null || !ScUiSettings.GunCrosshair || !ScGunCrosshair.HoldingGun(player)) return;
        SubsystemScGunBlockBehavior guns = null;
        try { guns = player.Project?.FindSubsystem<SubsystemScGunBlockBehavior>(false); } catch (NullReferenceException) { }
        if (guns is null) return;
        isVisible = false;
    }

    public override void OnIDrawableAdded(SubsystemDrawing subsystemDrawing, IDrawable drawable, bool skippedByOtherMods, out bool skip) =>
        skip=ScLinFirstPersonCompatibility.Register(subsystemDrawing,drawable,skippedByOtherMods);

    public override void OnFirstPersonModelDrawing(ComponentFirstPersonModel componentFirstPersonModel, Camera camera, int itemValue, ref Matrix matrix, out bool skip) {
        skip = false;
        itemValue = componentFirstPersonModel.Project.FindSubsystem<SubsystemScC4>()?.ViewmodelValue(componentFirstPersonModel.m_componentPlayer, itemValue) ?? itemValue;
        itemValue = componentFirstPersonModel.Project.FindSubsystem<SubsystemScGrenades>()?.ViewmodelValue(componentFirstPersonModel.m_componentPlayer,itemValue) ?? itemValue;
        int variant = KnifeAnimationController.ResolveVariant(itemValue);
        if (variant < 0) {
            // A non-CS item drawn here can be vanilla's lagging m_value: a swap animation toward a vanilla block cannot be
            // cut short, so after scrolling on into a CS item the old block is drawn for up to half a second more. Treating
            // that as "no CS item" reset the hands every frame and SubsystemScGunBlockBehavior restarted the draw (and its
            // sound) the next (post-mp-bugs-20260930 §4). The held item itself is followed by that subsystem every frame.
            if (KnifeQa.Active || !KnifeAnimationController.FollowHeldItemOnly) KnifeAnimationController.Update(componentFirstPersonModel, itemValue);
            return;
        }

        KnifeRigPose pose = KnifeAnimationController.Update(componentFirstPersonModel, itemValue);
        if (pose is null) return;

        // The complete CSMC renderer owns weapon and arms. Returning skip=true
        // prevents SC from applying block offsets, generic poke/swap animation,
        // or drawing the old approximate model on top.
        //
        // The render states are put back the way the engine had them: our draws set
        // their own (0.20.1 made the PBR pass set Opaque, after the AUG lens batch
        // left Additive behind and the arms came out translucent), and whatever the
        // engine draws after this hook expects the state it set, not ours.
        BlendState blend = Display.BlendState;
        DepthStencilState depth = Display.DepthStencilState;
        RasterizerState rasterizer = Display.RasterizerState;
        Rectangle scissor=Display.ScissorRectangle;
        try {
            // The finish is read from the held item's record here and cleared straight after, so nothing
            // else in the frame can draw a weapon under another weapon's skin.
            CsmcFirstPersonRenderer.SkinId = Terrain.ExtractContents(itemValue) == BlocksManager.GetBlockIndex<ScGunBlock>(true)
                ? ScGunBlock.SkinOf(itemValue) : ScGunSkinCatalog.None;
            Display.ScissorRectangle=ScCameraViewport.Clip(camera.ViewportSize,camera.ViewportMatrix,scissor);
            skip = CsmcFirstPersonRenderer.Draw(componentFirstPersonModel, camera, variant, pose, itemValue);
        }
        finally {
            CsmcFirstPersonRenderer.SkinId = ScGunSkinCatalog.None;
            Display.BlendState = blend;
            Display.DepthStencilState = depth;
            Display.RasterizerState = rasterizer;
            Display.ScissorRectangle=scissor;
        }
    }
}
