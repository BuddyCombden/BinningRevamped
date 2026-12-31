using System;
using BinningRevamped.Framework;
using BinningRevamped.Integrations;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace BinningRevamped;

/// <summary>The mod entry point.</summary>
public sealed class ModEntry : Mod
{
    internal static ModEntry Instance { get; private set; }
    internal static string ModId => Instance.ModManifest.UniqueID;
    internal static ModConfig Config { get; private set; }
    internal static ITranslationHelper I18n => Instance.Helper.Translation;

    internal static BinManager Bins { get; private set; }
    internal static LootEngine Loot { get; private set; }
    internal static SkillManager Skill { get; private set; }
    internal static ItemManager Items { get; private set; }
    internal static MapEditor Maps { get; private set; }
    internal static PileManager Piles { get; private set; }
    private static StardewModdingAPI.Utilities.PerScreen<Ransack> RansackScreens;
    /// <summary>One per split-screen player: what they have searched and see marked (D-062).</summary>
    internal static Ransack Ransacking => RansackScreens.Value;
    internal static Investigation Investigate { get; private set; }
    internal static EventGarbage Events { get; private set; }
    internal static Detection Detection { get; private set; }
    private static readonly StardewModdingAPI.Utilities.PerScreen<SoundRing> RingScreens = new(() => new SoundRing());
    internal static SoundRing Ring => RingScreens.Value;

    internal static void Log(string message, LogLevel level = LogLevel.Trace) => Instance.Monitor.Log(message, level);

    public override void Entry(IModHelper helper)
    {
        Instance = this;
        // read the file as saved first: ReadConfig fills in and writes back every missing key, which would hide which defaults it was saved with
        Newtonsoft.Json.Linq.JObject raw = null;
        try { raw = helper.Data.ReadJsonFile<Newtonsoft.Json.Linq.JObject>("config.json"); }
        catch (Exception ex) { this.Monitor.Log($"Couldn't read config.json for old defaults: {ex.Message}", LogLevel.Trace); }
        Config = helper.ReadConfig<ModConfig>();
        // GI-067: pillaging is ransacking now; carry the old settings over once
        try
        {
            if (raw != null && raw["Ransacking"] == null && raw["Pillaging"] != null)
            {
                Config.Ransacking = raw.Value<bool?>("Pillaging") ?? true;
                Config.ShowRansackTargets = raw.Value<bool?>("ShowPillageTargets") ?? true;
                Config.RansackFriendshipPenalty = raw.Value<int?>("PillageFriendshipPenalty") ?? Config.RansackFriendshipPenalty;
                Config.RansackExtraNoise = raw.Value<int?>("PillageExtraNoise") ?? 0;
                helper.WriteConfig(Config);
            }
        }
        catch (Exception ex) { this.Monitor.Log($"Couldn't carry over the pillaging settings: {ex.Message}", LogLevel.Trace); }
        // GI-050: move the old default level bonuses to the new ones (values you changed yourself are kept)
        // D-036: piles hold 3 by default now
        if (Config.PileCapacity == 4)
        {
            Config.PileCapacity = 3;
            helper.WriteConfig(Config);
        }
        // GI-078 follow-up: a plain can holds 3 now (5 was the old default for every can); a value you changed yourself is kept
        try
        {
            if (raw != null && ((int?)raw["CapacityDefaultsVersion"] ?? 0) < 1)
            {
                if (Config.MaxItemsPerBin == 5)
                    Config.MaxItemsPerBin = 3;
                Config.CapacityDefaultsVersion = 1;
                helper.WriteConfig(Config);
            }
        }
        catch (Exception ex) { this.Monitor.Log($"Couldn't move the item limit default: {ex.Message}", LogLevel.Trace); }
        // GI-059: the cave opens at level 4 now (with 3 hearts with Linus and his trash can scene)
        if (Config.CaveMinLevel == 10)
        {
            Config.CaveMinLevel = 4;
            helper.WriteConfig(Config);
        }
        // GI-072 / GI-067 follow-up: new defaults replace the old ones once (values you changed yourself are kept)
        try
        {
            // version 2 was stamped on old files without moving their values (0.26.0 to 0.27.0), so 2 counts as old too
            if (raw != null && ((int?)raw["StoryDefaultsVersion"] ?? 1) < 3)
            {
                if (Config.CaveMinLevel == 4)
                    Config.CaveMinLevel = 0;
                if (Config.CaveMinLinusHearts == 3)
                    Config.CaveMinLinusHearts = 2;
                Config.StoryDefaultsVersion = 3;
                helper.WriteConfig(Config);
            }
            if (raw != null && ((int?)raw["RansackDefaultsVersion"] ?? 1) < 3)
            {
                // GI-067 follow-ups: 3, then 4, then 10 for chances; 4, then 10 for finds. A limit you set yourself stays.
                if (Math.Abs(Config.RansackRegionChanceCap - 3) < 0.0001 || Math.Abs(Config.RansackRegionChanceCap - 4) < 0.0001)
                    Config.RansackRegionChanceCap = 10;
                if (Config.RansackRegionItemCap == 4)
                    Config.RansackRegionItemCap = 10;
                Config.RansackDefaultsVersion = 3;
                helper.WriteConfig(Config);
            }
            if (raw != null && ((int?)raw["LevelDefaultsVersion"] ?? 1) < 2)
            {
                if (Math.Abs(Config.PerLevelFillBonus - 0.01f) < 0.00001f)
                    Config.PerLevelFillBonus = 0.005f; // D-061
                Config.LevelDefaultsVersion = 2;
                helper.WriteConfig(Config);
            }
            if (raw != null && ((int?)raw["LevelDefaultsVersion"] ?? 1) < 3)
            {
                if (Math.Abs(Config.PerLevelFillBonus - 0.005f) < 0.00001f)
                    Config.PerLevelFillBonus = 0.0025f; // 0.30.0 rebalance
                Config.LevelDefaultsVersion = 3;
                helper.WriteConfig(Config);
            }
            if (raw != null && ((int?)raw["XpDefaultsVersion"] ?? 0) < 1)
            {
                if (Math.Abs(Config.XpItemBase - 2f) < 0.00001f)
                    Config.XpItemBase = 2.5f; // 0.30.0 rebalance
                Config.XpDefaultsVersion = 1;
                helper.WriteConfig(Config);
            }
            if (raw != null && ((int?)raw["NoiseDefaultsVersion"] ?? 1) < 2)
            {
                if (Config.MinNoiseRadius == 2)
                    Config.MinNoiseRadius = 3; // GI-074 follow-up
                Config.NoiseDefaultsVersion = 2;
                helper.WriteConfig(Config);
            }
        }
        catch (Exception ex) { this.Monitor.Log($"Couldn't update the story, ransack and noise defaults: {ex.Message}", LogLevel.Trace); }
        // GI-061: the stats text is black by default now
        if (Config.StatsTextColor == "Brown" && !Config.StatsTextColorChosen)
        {
            Config.StatsTextColor = "Black";
            Config.StatsTextColorChosen = true;
            helper.WriteConfig(Config);
        }
        // GI-054: the same for the picker table
        if (Config.PickerReach != null && System.Linq.Enumerable.SequenceEqual(Config.PickerReach, new[] { 1, 1, 2, 2, 2, 2, 3 }))
        {
            Config.PickerReach = new[] { 1, 1, 1, 2, 2, 2, 3 };
            helper.WriteConfig(Config);
        }
        if (Config.PickerNoiseAdded != null && System.Linq.Enumerable.SequenceEqual(Config.PickerNoiseAdded, new[] { 2, 2, 2, 2, 1, 1, 1 }))
        {
            Config.PickerNoiseAdded = new[] { 2, 2, 1, 1, 1, 0, 0 };
            helper.WriteConfig(Config);
        }
        if (Math.Abs(Config.PerLevelFillBonus - 0.003f) < 0.00001f || Math.Abs(Config.PerLevelRarityBonus - 0.02f) < 0.00001f)
        {
            if (Math.Abs(Config.PerLevelFillBonus - 0.003f) < 0.00001f)
                Config.PerLevelFillBonus = 0.005f;
            if (Math.Abs(Config.PerLevelRarityBonus - 0.02f) < 0.00001f)
                Config.PerLevelRarityBonus = 0.015f;
            helper.WriteConfig(Config);
        }
        if (Config.MigrateDefaults())
            helper.WriteConfig(Config); // D-029 numbers replace the 0.13.0 defaults

        Loot = new LootEngine(helper, this.Monitor);
        Bins = new BinManager(helper, this.Monitor);
        Skill = new SkillManager(helper, this.Monitor);
        Items = new ItemManager(helper, this.Monitor);
        Maps = new MapEditor(helper, this.Monitor);
        Piles = new PileManager(helper, this.Monitor);
        Events = new EventGarbage(helper, this.Monitor);
        Events.Load(Loot);
        Investigate = new Investigation(this.Monitor);
        RansackScreens = new(() => new Ransack(helper, this.Monitor));
        Outfit.Register(helper);
        LevelUpMenuSizer.Register(helper);
        DumpsterCave.Register(helper, this.Monitor);
        CaveJunimos.Register(helper, this.Monitor); // GI-073 / GI-072
        Story.Register(this.Monitor); // GI-080
        Detection = new Detection();
        _ = new Commands(helper, this.Monitor);

        if (helper.ModRegistry.IsLoaded("drbirbdev.BinningSkill"))
            this.Monitor.Log("Binning Skill (drbirbdev) is also installed. Both mods replace the garbage can code, so remove one of them: they will conflict.", LogLevel.Error);

        Patches.Apply(this.ModManifest.UniqueID, this.Monitor);
        Loot.RegisterQueries();

        helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
        helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        // other mods' items are all in place by the first morning; both checks come before anything rolls
        helper.Events.GameLoop.DayStarted += (_, _) => { Loot.DropMissingRows(); Bins.DropMissingItems(); };
        helper.Events.GameLoop.DayStarted += (_, _) => { Ransacking.Invalidate(); if (Context.ScreenId == 0) Investigate.Clear(); Skill.Refresh(); Bins.OnDayStarted(); Story.OnDayStarted(); Statistics.ScanClothes(Game1.player); ExtraItems.ResetTastes(); };
        helper.Events.GameLoop.TimeChanged += (_, e) => Bins.OnTimeChanged(e.NewTime);
        helper.Events.GameLoop.Saving += (_, _) => { Outfit.Restore(Game1.player, poof: false); Skill.NoteTopExperience(Game1.player); Bins.Save(); };
        helper.Events.GameLoop.DayEnding += (_, _) => { Outfit.Restore(Game1.player, poof: false); Bins.OnDayEnding(); };
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => { Bins.Reset(); Skill.Refresh(); };
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => { Outfit.ResetForTitle(); Ring.Clear(); if (Context.ScreenId == 0) Investigate.Clear(); };
        helper.Events.Player.Warped += (_, e) => { if (e.IsLocalPlayer) Ring.Clear(); if (e.IsLocalPlayer) { Story.OnWarped(); Outfit.Restore(Game1.player, poof: false); Ransacking.OnWarped(e.NewLocation, e.Player); ReactionIcons.Clear(); Bins.OnWarped(e.NewLocation); DumpsterCave.OnWarped(e.NewLocation); } };
        helper.Events.Display.MenuChanged += this.OnMenuChanged;
        helper.Events.Input.ButtonPressed += this.OnButtonPressed;
        helper.Events.Input.ButtonsChanged += (_, _) =>
        {
            // GI-028: straight to this mod's config page
            if (Config.OpenConfigKey.JustPressed() && Context.IsPlayerFree)
                this.Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu")?.OpenModMenu(this.ModManifest);
            // GI-055: switch the trash picker off and on
            if (Config.PickerToggleKey.JustPressed() && Context.IsPlayerFree)
                ItemManager.TogglePicker(Game1.player);
            // GI-039: the statistics wall from anywhere, for testing
            if (Config.StatsMenuKey.JustPressed() && Context.IsPlayerFree)
                Game1.activeClickableMenu = new StatsMenu();
        };
        FriendshipGuard.Register(helper);
        helper.Events.World.ObjectListChanged += (_, e) => PersonalCans.OnObjectListChanged(e);
        helper.Events.Multiplayer.ModMessageReceived += (_, e) => { Bins.OnMessage(e); Investigate.OnMessage(e); ReactionIcons.OnMessage(e); };
        helper.Events.GameLoop.UpdateTicked += (_, e) => { if (Context.IsWorldReady) Loot.Fish.Update(Config.FishBudgetMs); if (e.IsMultipleOf(4)) LevelUpMenuSizer.Update(); Outfit.Update(e); if (Context.IsWorldReady) Ring.Update(); if (Context.IsWorldReady) ItemManager.UpdateWindup(Game1.player); if (Context.IsWorldReady) Bins.UpdatePullQueue(); if (Context.IsWorldReady) CaveJunimos.Update(Game1.currentGameTime?.ElapsedGameTime.TotalMilliseconds ?? 16.7); if (e.IsMultipleOf(15)) { Investigate.Update(); if (Context.IsWorldReady) Bins.UpdateRattle(); } if (e.IsMultipleOf(30) && Context.IsWorldReady) { ItemManager.UpdateComposters(Game1.currentLocation); DumpsterCave.UpdateGlows(Game1.currentLocation); } };
        helper.Events.Multiplayer.PeerConnected += (_, e) => { if (Context.IsMainPlayer && Context.IsWorldReady) Bins.BroadcastAll(e.Peer.PlayerID); };
        helper.Events.Player.InventoryChanged += (_, e) => { if (e.IsLocalPlayer) { Piles.OnInventoryChanged(e); ItemManager.ConvertCarried(e.Player); Statistics.RecordClothes(e.Player, e.Added); } };
        helper.Events.GameLoop.SaveLoaded += (_, _) => { ItemManager.ConvertCarried(Game1.player); ItemManager.ConvertEverywhere(); ItemManager.SyncPickerFlags(Game1.player); BinManager.PublishGarbageDay(); Game1.player.modData.Remove(Outfit.HiddenKey); Statistics.MigrateNames(Game1.player); };
        helper.Events.Display.RenderedHud += (_, e) => { StatusTooltip.Draw(e.SpriteBatch); Ransacking.DrawHover(e.SpriteBatch); };
        helper.Events.Display.RenderedWorld += (_, e) => { NoiseDebug.Draw(e.SpriteBatch); Sparkles.Draw(e.SpriteBatch); Ransacking.Draw(e.SpriteBatch); DumpsterCave.DrawRemoverSparkle(e.SpriteBatch); ReactionIcons.Draw(e.SpriteBatch); };
        helper.Events.Content.AssetRequested += (_, e) => { ExtraItems.OnAssetRequested(e); Outfit.OnAssetRequested(e); Story.OnAssetRequested(e); Temperament.OnAssetRequested(e); Items.OnAssetRequested(e); DumpsterCave.OnAssetRequested(e, helper); Maps.OnAssetRequested(e); Piles.OnAssetRequested(e); };
    }

    private void OnGameLaunched(object sender, GameLaunchedEventArgs e)
    {
        WolIntegration.Apply(new HarmonyLib.Harmony(this.ModManifest.UniqueID + ".wol"), this.Helper, this.Monitor); // before the skill exists, so Walk of Life sees the hook from the start
        Skill.Register();
        this.RegisterConfigMenu();
    }

    private void OnSaveLoaded(object sender, SaveLoadedEventArgs e)
    {
        Bins.Load();
        Skill.Refresh();
        Bins.Discover();
        Maps.RefreshVisuals(Game1.currentLocation);
    }

    /// <summary>D-024: a trash picker reaches cans one tile further than hands do.</summary>
    private void OnButtonPressed(object sender, ButtonPressedEventArgs e)
    {
        // the Module Remover swings as the game's own pickaxe; with the modifier held it winds up first and takes every module off
        if (Context.IsPlayerFree && e.Button.IsUseToolButton() && ItemManager.IsRemover(Game1.player.CurrentTool) && Config.RemoveAllModifier.IsDown())
        {
            this.Helper.Input.Suppress(e.Button);
            if (Game1.player.CanMove && !Game1.player.UsingTool)
            {
                Game1.player.faceGeneralDirection(e.Cursor.AbsolutePixels);
                Items.StartRemoveAll(Game1.player);
            }
            return;
        }
        if (!Context.IsPlayerFree || !e.Button.IsActionButton())
            return;
        Farmer who = Game1.player;
        GameLocation location = who.currentLocation;
        if (location?.Name == "Railroad")
        {
            // the dumpster that leads down to the cave
            Microsoft.Xna.Framework.Vector2 used = e.Button.TryGetController(out _) ? who.GetGrabTile() : e.Cursor.GrabTile;
            if (DumpsterCave.TryEnter(location, used, who))
            {
                this.Helper.Input.Suppress(e.Button);
                return;
            }
        }
        if (location?.Name == DumpsterCave.LocationName)
        {
            Microsoft.Xna.Framework.Vector2 clicked = e.Button.TryGetController(out _) ? who.GetGrabTile() : e.Cursor.GrabTile;
            if (DumpsterCave.TryTalkToJunimo(location, clicked, who))
            {
                this.Helper.Input.Suppress(e.Button);
                return;
            }
        }
        if (location != null)
        {
            // Little Thief: containers on the map
            Microsoft.Xna.Framework.Vector2 used = e.Button.TryGetController(out _) ? who.GetGrabTile() : e.Cursor.GrabTile;
            if (PersonalCans.TryFind(location, used, out Microsoft.Xna.Framework.Vector2 ownCan) && Math.Max(Math.Abs(ownCan.X - who.Tile.X), Math.Abs(ownCan.Y - who.Tile.Y)) <= 1)
            {
                // GI-033: your own trash can searches like a world can
                this.Helper.Input.Suppress(e.Button);
                who.faceGeneralDirection(ownCan * 64f + new Microsoft.Xna.Framework.Vector2(32f, 32f));
                location.CheckGarbage(PersonalCans.IdFor(location, ownCan), ownCan, who);
                return;
            }
            if (Piles.TryUse(location, used, who))
            {
                this.Helper.Input.Suppress(e.Button);
                return;
            }
            if (Ransacking.TryUse(location, e.Button.TryGetController(out _) ? who.GetGrabTile() : e.Cursor.Tile, who.GetGrabTile(), who))
            {
                this.Helper.Input.Suppress(e.Button);
                return;
            }
        }
        var buildings = location?.Map?.GetLayer("Buildings");
        if (buildings == null || ItemManager.GetActivePicker(who) is not Tier pickerTier)
            return;
        int reach = ItemManager.PickerReach(pickerTier);

        string CanAt(Microsoft.Xna.Framework.Vector2 at) => at.X >= 0 && at.Y >= 0 && at.X < buildings.LayerWidth && at.Y < buildings.LayerHeight ? BinManager.GetCanId(buildings.Tiles[(int)at.X, (int)at.Y]) : null;

        Microsoft.Xna.Framework.Vector2 tile;
        if (e.Button.TryGetController(out _))
        {
            // controller: the can straight ahead, just past normal reach
            Microsoft.Xna.Framework.Vector2 step = who.FacingDirection switch { 0 => new(0, -1), 1 => new(1, 0), 2 => new(0, 1), _ => new(-1, 0) };
            tile = who.Tile + step * (1 + reach);
            if (CanAt(who.Tile + step) != null)
                return;
        }
        else
        {
            tile = e.Cursor.Tile;
            if (CanAt(tile) == null)
                tile += new Microsoft.Xna.Framework.Vector2(0, 1); // clicked the lid
        }
        string id = CanAt(tile);
        if (id == null)
            return;
        float distance = Math.Max(Math.Abs(tile.X - who.Tile.X), Math.Abs(tile.Y - who.Tile.Y));
        if (reach <= 0 || distance <= 1 || distance > 1 + reach)
            return; // in normal reach (the game handles it) or too far even for the picker

        this.Helper.Input.Suppress(e.Button);
        who.faceGeneralDirection(tile * 64f + new Microsoft.Xna.Framework.Vector2(32f, 32f));
        location.CheckGarbage(id, tile, who);
    }

    private void OnMenuChanged(object sender, MenuChangedEventArgs e)
    {
        Items.OnMenuChanged(e);
        if (e.OldMenu != null && Context.IsWorldReady)
            Skill.CheckProfessionsChanged(); // e.g. after a level-up choice or the statue of uncertainty
    }

    private void RegisterConfigMenu()
    {
        var menu = this.Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu");
        if (menu == null)
            return;
        Func<string> T(string key) => () => I18n.Get(key);
        menu.Register(this.ModManifest, () => Config = new ModConfig(), () => { this.Helper.WriteConfig(Config); this.Helper.GameContent.InvalidateCache("Data/Characters"); if (Context.IsWorldReady) { BinManager.PublishGarbageDay(); Bins.SendRules(); } });

        menu.AddKeybindList(this.ModManifest, () => Config.OpenConfigKey, v => Config.OpenConfigKey = v, T("config.OpenConfigKey"), T("config.OpenConfigKey.tooltip"));
        menu.AddKeybindList(this.ModManifest, () => Config.RemoveAllModifier, v => Config.RemoveAllModifier = v, T("config.RemoveAllModifier"), T("config.RemoveAllModifier.tooltip"));
        menu.AddNumberOption(this.ModManifest, () => Config.RemoveAllWindupMs, v => Config.RemoveAllWindupMs = v, T("config.RemoveAllWindupMs"), T("config.RemoveAllWindupMs.tooltip"), 150, 2000, 50);
        menu.AddTextOption(this.ModManifest, () => Config.StatsTextColor, v => Config.StatsTextColor = v, T("config.StatsTextColor"), T("config.StatsTextColor.tooltip"), new[] { "Brown", "Cream", "White", "Black" }, v => T($"config.StatsTextColor.{v}")());
        menu.AddBoolOption(this.ModManifest, () => Config.InvestigatorTemperaments, v => Config.InvestigatorTemperaments = v, T("config.InvestigatorTemperaments"), T("config.InvestigatorTemperaments.tooltip"));
        menu.AddKeybindList(this.ModManifest, () => Config.PickerToggleKey, v => Config.PickerToggleKey = v, T("config.PickerToggleKey"), T("config.PickerToggleKey.tooltip"));
        menu.AddKeybindList(this.ModManifest, () => Config.StatsMenuKey, v => Config.StatsMenuKey = v, T("config.StatsMenuKey"), T("config.StatsMenuKey.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.UpgradeNotifications, v => Config.UpgradeNotifications = v, T("config.UpgradeNotifications"), T("config.UpgradeNotifications.tooltip"));
        menu.AddSectionTitle(this.ModManifest, T("config.section.bins"));
        menu.AddNumberOption(this.ModManifest, () => Config.TimeBlockHours, v => Config.TimeBlockHours = v, T("config.TimeBlockHours"), T("config.TimeBlockHours.tooltip"), 1, 20);
        menu.AddNumberOption(this.ModManifest, () => Config.MaxItemsPerBin, v => Config.MaxItemsPerBin = v, T("config.MaxItemsPerBin"), T("config.MaxItemsPerBin.tooltip"), 1, 10);
        menu.AddBoolOption(this.ModManifest, () => Config.TakeAllOnSearch, v => Config.TakeAllOnSearch = v, T("config.TakeAllOnSearch"), T("config.TakeAllOnSearch.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.OneNoiseWaveAtATime, v => Config.OneNoiseWaveAtATime = v, T("config.OneNoiseWaveAtATime"), T("config.OneNoiseWaveAtATime.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.GarbageDay, v => Config.GarbageDay = v, T("config.GarbageDay"), T("config.GarbageDay.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.GarbageDayEffects, v => Config.GarbageDayEffects = v, T("config.GarbageDayEffects"), T("config.GarbageDayEffects.tooltip"));
        menu.AddNumberOption(this.ModManifest, () => Config.GarbageDayOfWeek, v => Config.GarbageDayOfWeek = v, T("config.GarbageDayOfWeek"), T("config.GarbageDayOfWeek.tooltip"), 1, 7, 1, v => this.Helper.Translation.Get($"day.{v}"));
        menu.AddNumberOption(this.ModManifest, () => Config.GarbageDayHour, v => Config.GarbageDayHour = v, T("config.GarbageDayHour"), T("config.GarbageDayHour.tooltip"), 6, 24, 1, v => Game1.getTimeOfDayString(v * 100 % 2400 == 0 && v == 24 ? 2400 : v * 100));
        menu.AddBoolOption(this.ModManifest, () => Config.LidLeansAgainstCan, v => Config.LidLeansAgainstCan = v, T("config.LidLeansAgainstCan"), T("config.LidLeansAgainstCan.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.LidRattle, v => Config.LidRattle = v, T("config.LidRattle"), T("config.LidRattle.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.TrashPiles, v => Config.TrashPiles = v, T("config.TrashPiles"), T("config.TrashPiles.tooltip"));
        menu.AddTextOption(this.ModManifest, () => Config.TrashCreationRate, v => Config.TrashCreationRate = v, T("config.TrashCreationRate"), T("config.TrashCreationRate.tooltip"), new[] { "Low", "Normal", "High" }, v => T($"config.TrashCreationRate.{v}")());
        menu.AddNumberOption(this.ModManifest, () => Config.MaxCraftedCansPerMap, v => Config.MaxCraftedCansPerMap = v, T("config.MaxCraftedCansPerMap"), T("config.MaxCraftedCansPerMap.tooltip"), 1, 10);
        menu.AddNumberOption(this.ModManifest, () => Config.PileCapacity, v => Config.PileCapacity = v, T("config.PileCapacity"), T("config.PileCapacity.tooltip"), 1, 12);
        menu.AddNumberOption(this.ModManifest, () => Config.MaxPilesPerLocation, v => Config.MaxPilesPerLocation = v, T("config.MaxPilesPerLocation"), T("config.MaxPilesPerLocation.tooltip"), 0, 12);
        menu.AddBoolOption(this.ModManifest, () => Config.ReskinAllCans, v => Config.ReskinAllCans = v, T("config.ReskinAllCans"), T("config.ReskinAllCans.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.WeeklyTierBonus, v => Config.WeeklyTierBonus = v, T("config.WeeklyTierBonus"), T("config.WeeklyTierBonus.tooltip"));

        menu.AddSectionTitle(this.ModManifest, T("config.section.detection"));
        menu.AddNumberOption(this.ModManifest, () => Config.BaseNoiseRadius, v => Config.BaseNoiseRadius = v, T("config.BaseNoiseRadius"), T("config.BaseNoiseRadius.tooltip"), 1, 15);
        menu.AddNumberOption(this.ModManifest, () => Config.NoisePerTier, v => Config.NoisePerTier = v, T("config.NoisePerTier"), T("config.NoisePerTier.tooltip"), 0, 3);
        menu.AddBoolOption(this.ModManifest, () => Config.LineOfSight, v => Config.LineOfSight = v, T("config.LineOfSight"), T("config.LineOfSight.tooltip"));
        menu.AddNumberOption(this.ModManifest, () => Config.WallThickness, v => Config.WallThickness = v, T("config.WallThickness"), T("config.WallThickness.tooltip"), 1, 4);
        menu.AddBoolOption(this.ModManifest, () => Config.ShowNoiseDebug, v => Config.ShowNoiseDebug = v, T("config.ShowNoiseDebug"), T("config.ShowNoiseDebug.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.ShowSoundRing, v => Config.ShowSoundRing = v, T("config.ShowSoundRing"), T("config.ShowSoundRing.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.AllWitnessesLoseFriendship, v => Config.AllWitnessesLoseFriendship = v, T("config.AllWitnessesLoseFriendship"), T("config.AllWitnessesLoseFriendship.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.CritterNotices, v => Config.CritterNotices = v, T("config.CritterNotices"), T("config.CritterNotices.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.VillagersInvestigate, v => Config.VillagersInvestigate = v, T("config.VillagersInvestigate"), T("config.VillagersInvestigate.tooltip"));
        menu.AddNumberOption(this.ModManifest, () => Config.SpeakerRudeModifier, v => Config.SpeakerRudeModifier = v, T("config.SpeakerRudeModifier"), T("config.SpeakerRudeModifier.tooltip"), -2000, 2000, 50);
        menu.AddNumberOption(this.ModManifest, () => Config.SpeakerPoliteModifier, v => Config.SpeakerPoliteModifier = v, T("config.SpeakerPoliteModifier"), T("config.SpeakerPoliteModifier.tooltip"), -2000, 2000, 50);
        menu.AddNumberOption(this.ModManifest, () => Config.SpeakerOutgoingModifier, v => Config.SpeakerOutgoingModifier = v, T("config.SpeakerOutgoingModifier"), T("config.SpeakerOutgoingModifier.tooltip"), -2000, 2000, 50);
        menu.AddNumberOption(this.ModManifest, () => Config.SpeakerShyModifier, v => Config.SpeakerShyModifier = v, T("config.SpeakerShyModifier"), T("config.SpeakerShyModifier.tooltip"), -2000, 2000, 50);
        menu.AddNumberOption(this.ModManifest, () => Config.SpeakerTeenBonus, v => Config.SpeakerTeenBonus = v, T("config.SpeakerTeenBonus"), T("config.SpeakerTeenBonus.tooltip"), -2000, 2000, 50);
        menu.AddNumberOption(this.ModManifest, () => Config.SpeakerChildBonus, v => Config.SpeakerChildBonus = v, T("config.SpeakerChildBonus"), T("config.SpeakerChildBonus.tooltip"), -2000, 2000, 50);
        menu.AddNumberOption(this.ModManifest, () => Config.LinusSpeakerBonus, v => Config.LinusSpeakerBonus = v, T("config.LinusSpeakerBonus"), T("config.LinusSpeakerBonus.tooltip"), 0, 10000, 50);

        menu.AddSectionTitle(this.ModManifest, T("config.section.wave"));
        menu.AddNumberOption(this.ModManifest, () => Config.NoiseWaveSpeed, v => Config.NoiseWaveSpeed = v, T("config.NoiseWaveSpeed"), T("config.NoiseWaveSpeed.tooltip"), 2f, 40f, 1f);
        menu.AddNumberOption(this.ModManifest, () => Config.NoiseWaveDuration, v => Config.NoiseWaveDuration = v, T("config.NoiseWaveDuration"), T("config.NoiseWaveDuration.tooltip"), 0f, 3f, 0.1f);
        menu.AddNumberOption(this.ModManifest, () => Config.DustPuffAlpha, v => Config.DustPuffAlpha = v, T("config.DustPuffAlpha"), T("config.DustPuffAlpha.tooltip"), 0f, 1f, 0.05f);
        menu.AddBoolOption(this.ModManifest, () => Config.NoiseWaveShakesPlants, v => Config.NoiseWaveShakesPlants = v, T("config.NoiseWaveShakesPlants"), T("config.NoiseWaveShakesPlants.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.NoiseWaveDropsItems, v => Config.NoiseWaveDropsItems = v, T("config.NoiseWaveDropsItems"), T("config.NoiseWaveDropsItems.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.NoiseWaveScattersCritters, v => Config.NoiseWaveScattersCritters = v, T("config.NoiseWaveScattersCritters"), T("config.NoiseWaveScattersCritters.tooltip"));

        menu.AddSectionTitle(this.ModManifest, T("config.section.skill"));
        menu.AddTextOption(this.ModManifest, () => Config.PrestigeMode, v => { Config.PrestigeMode = v; Skill.Refresh(); }, T("config.PrestigeMode"), T("config.PrestigeMode.tooltip"), new[] { "Auto", "Always", "Never" });
        menu.AddTextOption(this.ModManifest, () => Config.Level10XpModifier, v => Config.Level10XpModifier = v, T("config.Level10XpModifier"), T("config.Level10XpModifier.tooltip"), new[] { "None", "WalkOfLife", "MasteryExtended", "Both", "Automatic" }, v => T($"config.Level10XpModifier.{v}")());
        menu.AddNumberOption(this.ModManifest, () => Config.XpEmptyBase, v => Config.XpEmptyBase = v, T("config.XpEmptyBase"), T("config.XpEmptyBase.tooltip"), 0, 20);
        menu.AddNumberOption(this.ModManifest, () => Config.XpItemBase, v => Config.XpItemBase = v, T("config.XpItemBase"), T("config.XpItemBase.tooltip"), 0f, 20f, 0.25f);
        menu.AddNumberOption(this.ModManifest, () => Config.XpRansackNothing, v => Config.XpRansackNothing = v, T("config.XpRansackNothing"), T("config.XpRansackNothing.tooltip"), 0, 20);
        menu.AddNumberOption(this.ModManifest, () => Config.XpRansackBase, v => Config.XpRansackBase = v, T("config.XpRansackBase"), T("config.XpRansackBase.tooltip"), 0, 20);
        menu.AddBoolOption(this.ModManifest, () => Config.QuietSearchesAreAStreak, v => Config.QuietSearchesAreAStreak = v, T("config.QuietSearchesAreAStreak"), T("config.QuietSearchesAreAStreak.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.Ransacking, v => Config.Ransacking = v, T("config.Ransacking"), T("config.Ransacking.tooltip"));
        menu.AddNumberOption(this.ModManifest, () => Config.RansackRestoreDays, v => Config.RansackRestoreDays = v, T("config.RansackRestoreDays"), T("config.RansackRestoreDays.tooltip"), 1, 14);
        menu.AddNumberOption(this.ModManifest, () => (float)Config.RansackRegionChanceCap, v => Config.RansackRegionChanceCap = v, T("config.RansackRegionChanceCap"), T("config.RansackRegionChanceCap.tooltip"), 0.5f, 40f, 0.5f);
        menu.AddNumberOption(this.ModManifest, () => Config.RansackRegionItemCap, v => Config.RansackRegionItemCap = v, T("config.RansackRegionItemCap"), T("config.RansackRegionItemCap.tooltip"), 1, 40);
        menu.AddBoolOption(this.ModManifest, () => Config.BecomeTrash, v => Config.BecomeTrash = v, T("config.BecomeTrash"), T("config.BecomeTrash.tooltip"));
        menu.AddTextOption(this.ModManifest, () => Config.SkillfulClothesBonuses, v => Config.SkillfulClothesBonuses = v, T("config.SkillfulClothesBonuses"), T("config.SkillfulClothesBonuses.tooltip"), new[] { "WhenInstalled", "Always", "Never" }, v => this.Helper.Translation.Get($"config.SkillfulClothesBonuses.{v}"));
        menu.AddBoolOption(this.ModManifest, () => Config.ShowRansackTargets, v => Config.ShowRansackTargets = v, T("config.ShowRansackTargets"), T("config.ShowRansackTargets.tooltip"));

        menu.AddSectionTitle(this.ModManifest, T("config.section.compat"));
        menu.AddBoolOption(this.ModManifest, () => Config.JimothyIntegration, v => Config.JimothyIntegration = v, T("config.JimothyIntegration"), T("config.JimothyIntegration.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.JimothyMakesPiles, v => Config.JimothyMakesPiles = v, T("config.JimothyMakesPiles"), T("config.JimothyMakesPiles.tooltip"));
        menu.AddBoolOption(this.ModManifest, () => Config.AddNewCans, v => Config.AddNewCans = v, T("config.AddNewCans"), T("config.AddNewCans.tooltip"));
    }
}
