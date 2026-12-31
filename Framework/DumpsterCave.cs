using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.GameData.Locations;
using StardewValley.GameData.WorldMaps;
using StardewValley.SpecialOrders.Objectives;
using xTile;
using xTile.Dimensions;
using xTile.Layers;
using xTile.Tiles;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace BinningRevamped.Framework;

/// <summary>The cave under the Railroad dumpster (D-013): your Binning mastery cave, with the ceremony, picker and statistics badges, the book of tips, the trash Junimos and a spare Module Remover.</summary>
/// <remarks>The map is your Custom_BinningRevamped_BinningMasteryCave.tmx (assets/DumpsterCave.tmx). Spots the code uses are in assets/cave_decor.json.</remarks>
internal static class DumpsterCave
{
    public sealed class DecorTile
    {
        public int X { get; set; }
        public int Y { get; set; }
        public string Layer { get; set; }
        public int Index { get; set; }
        public string Action { get; set; }
        public bool Passable { get; set; }
    }

    public sealed class Decor
    {
        public int[] Entry { get; set; } = { 7, 13 };
        public string FurnitureSheet { get; set; } = "TileSheets/furniture_3";
        public int FurnitureColumns { get; set; } = 13;
        public int FurnitureRows { get; set; } = 27;
        public int[] Statue { get; set; } = { 13, 3 };
        /// <summary>GI-041: top-left tile of the 5x5 alcove on the map (the lit wall icons are drawn from it), and its two side badges.</summary>
        public int[] Alcove { get; set; } = { 11, 0 };
        public int[] Grabber { get; set; } = { 11, 4 };
        public int[] Stats { get; set; } = { 15, 4 };
        public List<int[]> Junimos { get; set; } = new();
        /// <summary>The minecart: using this tile gives each player one Module Remover.</summary>
        public int[] Scraper { get; set; } = { 4, 8 };
        /// <summary>Where the minecart's sparkle rises from until you've taken it (tiles; fractions allowed).</summary>
        public float[] ScraperSparkle { get; set; } = { 4f, 7.3125f };
        /// <summary>GI-073: the book of tips.</summary>
        public int[] Journal { get; set; } = { 13, 11 };
        public List<DecorTile> Tiles { get; set; } = new();
    }

    private static IModHelper Helper;
    private static IMonitor Monitor;
    private static Decor Data = new();
    public static string LocationName => $"{ModEntry.ModId}_DumpsterCave";
    private static string MapAsset => $"Maps/{ModEntry.ModId}_DumpsterCave";
    private static string ScraperFlag => $"{ModEntry.ModId}_CaveScraper";
    public static readonly Point[] DumpsterTiles = { new(28, 36), new(29, 36) };

    public static void Register(IModHelper helper, IMonitor monitor)
    {
        Helper = helper;
        Monitor = monitor;
        Data = helper.Data.ReadJsonFile<Decor>("assets/cave_decor.json") ?? new Decor();
        GameLocation.RegisterTileAction($"{ModEntry.ModId}_Statue", (location, _, who, _) => { ModEntry.Skill.UseStatue(location, who); return true; });
        GameLocation.RegisterTileAction($"{ModEntry.ModId}_Bench", (location, _, who, _) => { UseBench(location, who); return true; });
        GameLocation.RegisterTileAction($"{ModEntry.ModId}_Journal", (_, _, who, _) => { ReadJournal(who); return true; });
        GameLocation.RegisterTileAction($"{ModEntry.ModId}_ScraperTable", (location, _, who, _) => { UseScraperTable(location, who); return true; });
        GameLocation.RegisterTileAction($"{ModEntry.ModId}_Stats", (location, _, who, _) => { UseStats(location, who); return true; });
    }

    public static void OnAssetRequested(AssetRequestedEventArgs e, IModHelper helper)
    {
        if (e.NameWithoutLocale.IsEquivalentTo(MapAsset))
        {
            e.LoadFromModFile<Map>("assets/DumpsterCave.tmx", AssetLoadPriority.Low); // GI-080: any other mod may replace the map
            e.Edit(asset => Decorate(asset.AsMap().Data), AssetEditPriority.Early); // or patch it
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Locations"))
        {
            e.Edit(asset => asset.AsDictionary<string, LocationData>().Data[LocationName] = new LocationData
            {
                DisplayName = ModEntry.I18n.Get("cave.name"),
                DefaultArrivalTile = new Point(Data.Entry[0], Data.Entry[1]),
                CreateOnLoad = new CreateLocationData { MapPath = MapAsset }
            }, AssetEditPriority.Early);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/WorldMap"))
        {
            e.Edit(asset => AddToWorldMap(asset.AsDictionary<string, WorldMapRegionData>().Data));
        }
    }

    /// <summary>GI-080: put the cave on the world map, at the Railroad dumpster, so the map page and mods that use it know where you are.</summary>
    private static void AddToWorldMap(IDictionary<string, WorldMapRegionData> regions)
    {
        foreach (WorldMapAreaData area in regions.Values.Where(r => r?.MapAreas != null).SelectMany(r => r.MapAreas))
        {
            WorldMapAreaPositionData railroad = area?.WorldPositions?.FirstOrDefault(p => p != null && (p.LocationName == "Railroad" || p.LocationNames?.Contains("Railroad") == true));
            if (railroad == null || area.WorldPositions.Any(p => p?.LocationName == LocationName))
                continue;
            Rectangle at = railroad.MapPixelArea.IsEmpty ? area.PixelArea : railroad.MapPixelArea;
            if (at.IsEmpty)
                continue;
            area.WorldPositions.Add(new WorldMapAreaPositionData
            {
                Id = LocationName,
                LocationName = LocationName,
                MapPixelArea = new Rectangle(at.X + (int)(at.Width * 0.4f), at.Y + (int)(at.Height * 0.6f), 2, 2), // the dumpster is about here on the Railroad
                ScrollText = ModEntry.I18n.Get("cave.name")
            });
            return;
        }
    }

    private static void Decorate(Map map)
    {
        Layer buildings = map.GetLayer("Buildings"), front = map.GetLayer("Front");
        if (buildings == null || front == null)
            return;
        // 2026-12-15: the map is your Custom_BinningRevamped_BinningMasteryCave.tmx, with the alcove, decor and lights built in.
        // Extra tiles from cave_decor.json "Tiles" (none today) still go on top, from the furniture sheet.
        if (Data.Tiles?.Count > 0)
        {
            TileSheet furniture = new("z_BinningRevamped_furniture", map, Data.FurnitureSheet, new Size(Data.FurnitureColumns, Data.FurnitureRows), new Size(16, 16));
            map.AddTileSheet(furniture);
            foreach (DecorTile tile in Data.Tiles)
            {
                Layer layer = tile.Layer == "Front" ? front : buildings;
                if (tile.X < 0 || tile.Y < 0 || tile.X >= layer.LayerWidth || tile.Y >= layer.LayerHeight)
                    continue;
                StaticTile placed = new(layer, furniture, BlendMode.Alpha, tile.Index);
                if (tile.Action != null)
                    placed.Properties["Action"] = $"{ModEntry.ModId}_{tile.Action}";
                if (tile.Passable)
                    placed.Properties["Passable"] = "T";
                layer.Tiles[tile.X, tile.Y] = placed;
            }
        }

        void Action((int X, int Y) at, string name)
        {
            if (at.X >= 0 && at.Y >= 0 && at.X < buildings.LayerWidth && at.Y < buildings.LayerHeight && buildings.Tiles[at.X, at.Y] != null)
                buildings.Tiles[at.X, at.Y].Properties["Action"] = $"{ModEntry.ModId}_{name}";
        }
        Action((Data.Statue[0], Data.Statue[1]), "Statue");
        Action((Data.Grabber[0], Data.Grabber[1]), "Bench");
        Action((Data.Stats[0], Data.Stats[1]), "Stats");
        Action((Data.Journal[0], Data.Journal[1]), "Journal"); // GI-073: the book stand
        Action((Data.Scraper[0], Data.Scraper[1]), "ScraperTable"); // the minecart with a spare Module Remover
    }

    /*********
    ** GI-062: lit wall icons in your alcove, drawn over the stone ones (local to each player)
    *********/
    private const int GlowId = 778950;
    private static readonly PerScreen<double> StatsGlowUntilScreens = new();
    private static double StatsGlowUntil { get => StatsGlowUntilScreens.Value; set => StatsGlowUntilScreens.Value = value; }
    private static readonly PerScreen<bool> StatsLitOnEntryScreens = new();
    private static bool StatsLitOnEntry { get => StatsLitOnEntryScreens.Value; set => StatsLitOnEntryScreens.Value = value; }
    private static readonly PerScreen<bool> WasStatsOpenScreens = new();
    private static bool WasStatsOpen { get => WasStatsOpenScreens.Value; set => WasStatsOpenScreens.Value = value; }
    private static readonly PerScreen<bool> WasInCaveScreens = new();
    private static bool WasInCave { get => WasInCaveScreens.Value; set => WasInCaveScreens.Value = value; }
    private static readonly PerScreen<int[]> OverlayShownScreens = new(() => new[] { -1, -1, -1 });
    private static int[] OverlayShown => OverlayShownScreens.Value;

    /// <summary>Picker: the active picker's tier; ceremony: once done; statistics: while open and 2 seconds after, or from the moment you walk in when the other two are lit, until you have opened and closed it.</summary>
    public static void UpdateGlows(GameLocation location)
    {
        if (location?.Name != LocationName)
        {
            WasInCave = false;
            return;
        }
        Story.CheckCaveReward(Game1.player); // GI-072
        Farmer who = Game1.player;
        int picker = ItemManager.GetActivePicker(who) is Tier t ? (int)t : -1;
        bool ceremony = ModEntry.Skill.HasPrestiged(who);
        if (!WasInCave)
        {
            WasInCave = true;
            StatsLitOnEntry = picker >= 0 && ceremony;
            for (int i = 0; i < 3; i++)
            {
                location.removeTemporarySpritesWithID(GlowId + i);
                OverlayShown[i] = -1;
            }
        }
        bool statsOpen = StatsMenu.IsOpen;
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        if (statsOpen)
            StatsGlowUntil = now + 2000;
        else if (WasStatsOpen)
            StatsLitOnEntry = false;
        WasStatsOpen = statsOpen;

        SetOverlay(location, 0, picker >= 0 ? picker : -1, 0, 3);
        SetOverlay(location, 1, ceremony ? 7 : -1, 2, 2);
        SetOverlay(location, 2, statsOpen || now < StatsGlowUntil || StatsLitOnEntry ? 8 : -1, 4, 3);
    }

    /// <summary>Show sprite <paramref name="sprite"/> of the wall icon sheet at alcove tile (x, y), or none for -1.</summary>
    private static void SetOverlay(GameLocation location, int which, int sprite, int x, int y)
    {
        int id = GlowId + which;
        if (OverlayShown[which] == sprite && (sprite < 0 || location.getTemporarySpriteByID(id) != null))
            return;
        location.removeTemporarySpritesWithID(id);
        OverlayShown[which] = sprite;
        if (sprite < 0)
            return;
        int tx = Data.Alcove[0] + x, ty = Data.Alcove[1] + y;
        location.temporarySprites.Add(new TemporaryAnimatedSprite($"Mods\\{ModEntry.ModId}\\WallIcons", new Rectangle(sprite * 16, 0, 16, 16), new Vector2(tx, ty) * 64f, flipped: false, 0f, Color.White)
        {
            interval = 9999999f,
            totalNumberOfLoops = 99999,
            scale = 4f,
            layerDepth = (ty * 64f + 63f) / 10000f,
            id = id
        });
    }

    /// <summary>GI-039: the statistics wall (it glows while open and for 2 seconds after).</summary>
    private static void UseStats(GameLocation location, Farmer who)
    {
        StatsGlowUntil = (Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0) + 2000;
        Game1.activeClickableMenu = new StatsMenu();
    }

    /*********
    ** Getting in
    *********/
    public static void WarpIn(Farmer who)
    {
        if (Game1.getLocationFromName(LocationName) == null)
        {
            Monitor.Log("The dumpster cave isn't part of this save yet. It is added the next time the save is loaded.", LogLevel.Warn);
            Game1.drawObjectDialogue(ModEntry.I18n.Get("cave.not_loaded"));
            return;
        }
        Game1.playSound("trashcanlid");
        Game1.warpFarmer(LocationName, Data.Entry[0], Data.Entry[1], 0);
    }

    /*********
    ** GI-041: the Railroad dumpster, closed until you open it, then the way into the cave
    *********/
    public static string OpenedFlag => $"{ModEntry.ModId}_DumpsterOpened";

    /// <summary>BR-217: shut the dumpster again (story reset), and redraw it if you're at the Railroad.</summary>
    public static void Close(Farmer who)
    {
        who.mailReceived.Remove(OpenedFlag);
        who.mailReceived.Remove(ScraperFlag); // the minecart's Module Remover can be taken again
        if (Game1.currentLocation?.Name == "Railroad")
            ApplyDumpster(Game1.currentLocation);
    }
    private static bool Earthy => Helper.ModRegistry.IsLoaded("DaisyNiko.EarthyRecolour");

    /// <summary>Draw your dumpster over the vanilla one (2x3 tiles, its bottom row on 28-29,36), open or closed for this player, in the season's colours.</summary>
    public static void ApplyDumpster(GameLocation location)
    {
        Map map = location?.Map;
        Layer buildings = map?.GetLayer("Buildings"), front = map?.GetLayer("Front");
        if (buildings == null || front == null)
            return;
        TileSheet sheet = map.GetTileSheet("z_BinningRevamped_dumpster");
        if (sheet == null)
        {
            sheet = new TileSheet("z_BinningRevamped_dumpster", map, $"Mods\\{ModEntry.ModId}\\Dumpster", new Size(8, 12), new Size(16, 16));
            map.AddTileSheet(sheet);
            map.LoadTileSheets(Game1.mapDisplayDevice);
        }
        int variant = (Game1.player.mailReceived.Contains(OpenedFlag) || Game1.player.eventsSeen.Contains(Story.CaveEvent) ? 1 : 0) + (Earthy ? 2 : 0);
        int season = location.GetSeasonIndex();
        for (int ty = 0; ty < 3; ty++)
        {
            for (int tx = 0; tx < 2; tx++)
            {
                int x = DumpsterTiles[0].X + tx, y = DumpsterTiles[0].Y - 2 + ty;
                int index = (season * 3 + ty) * 8 + variant * 2 + tx;
                if (ty == 2)
                {
                    Tile old = buildings.Tiles[x, y];
                    StaticTile tile = new(buildings, sheet, BlendMode.Alpha, index);
                    if (old != null)
                    {
                        foreach (var property in old.Properties)
                            tile.Properties[property.Key] = property.Value;
                    }
                    buildings.Tiles[x, y] = tile;
                }
                else
                    front.Tiles[x, y] = new StaticTile(front, sheet, BlendMode.Alpha, index);
            }
        }
    }

    /// <summary>Using the Railroad dumpster. Once Linus has sent you, it asks to open it (then shows it open) and offers the hole in the back; after that a click takes you straight down. Returns true if handled here.</summary>
    public static bool TryEnter(GameLocation location, Vector2 tile, Farmer who)
    {
        if (location?.Name != "Railroad" || !(DumpsterTiles.Contains(new Point((int)tile.X, (int)tile.Y)) || DumpsterTiles.Contains(new Point((int)tile.X, (int)tile.Y + 1)) || DumpsterTiles.Contains(new Point((int)tile.X, (int)tile.Y + 2))))
            return false;
        if (who.eventsSeen.Contains(Story.CaveEvent) && who.mailReceived.Add(OpenedFlag))
            Monitor.Log("Dumpster: the cave scene is already seen on this save, so it counts as open.", LogLevel.Debug); // saves that already went down before 0.17.0
        bool levelMet = ModEntry.Skill.GetLevel(who) >= ModEntry.Config.CaveMinLevel;
        bool opened = who.mailReceived.Contains(OpenedFlag) && levelMet;
        bool linusSent = who.hasQuest(Story.QuestId) || who.eventsSeen.Contains(Story.DoorstepEvent) || who.eventsSeen.Contains(Story.CaveEvent);
        if (DruidTower.ActiveWarp(location) is { } towerWarp)
        {
            AskWhichWay(location, who, towerWarp, opened, canOpen: levelMet && linusSent);
            return true;
        }
        if (opened)
        {
            Monitor.Log("Dumpster: already open for this player; going down.", LogLevel.Debug);
            WarpIn(who);
            return true;
        }
        // a special order may be using the dumpster as its drop box: leave that alone
        if (Game1.player.team.specialOrders.Any(order => order.objectives.OfType<DonateObjective>().Any(o => o.dropBox.Value == "Dumpster" && !o.IsComplete())))
        {
            Monitor.Log("Dumpster: a special order is using it as its drop box, so the click is left to the game.", LogLevel.Debug);
            return false;
        }
        if (ModEntry.Skill.GetLevel(who) < ModEntry.Config.CaveMinLevel)
        {
            Monitor.Log($"Dumpster: locked, Binning level {ModEntry.Skill.GetLevel(who)} is below CaveMinLevel {ModEntry.Config.CaveMinLevel}.", LogLevel.Debug);
            Game1.drawObjectDialogue(ModEntry.I18n.Get("cave.locked"));
            return true;
        }
        if (!linusSent)
        {
            Monitor.Log("Dumpster: locked, Linus hasn't sent this player yet (no quest, doorstep scene unseen).", LogLevel.Debug);
            Game1.drawObjectDialogue(ModEntry.I18n.Get("cave.locked"));
            return true;
        }
        AskToOpen(location);
        return true;
    }

    /// <summary>Sword &amp; Sorcery's shortcut shares the dumpster: ask which way to go. The cave is only offered once this player can use it; until it has been opened, it asks to open it first.</summary>
    private static void AskWhichWay(GameLocation location, Farmer who, string towerWarp, bool opened, bool canOpen)
    {
        Monitor.Log($"Dumpster: Sword & Sorcery's Druid Tower shortcut is active, so asking which way (cave {(opened ? "open" : canOpen ? "can be opened" : "locked")}).", LogLevel.Debug);
        List<Response> ways = new();
        if (opened || canOpen)
            ways.Add(new("Cave", ModEntry.I18n.Get("cave.way.cave")));
        ways.Add(new("Tower", ModEntry.I18n.Get("cave.way.tower")));
        // a special order's drop box is on the same dumpster: keep it reachable
        string dropBox = Game1.player.team.specialOrders.Any(order => order.objectives.OfType<DonateObjective>().Any(o => o.dropBox.Value == "Dumpster" && !o.IsComplete()))
            ? DumpsterTiles.Select(p => location.doesTileHaveProperty(p.X, p.Y, "Action", "Buildings")).FirstOrDefault(p => p?.StartsWith("DropBox") == true)
            : null;
        if (dropBox != null)
            ways.Add(new("Donate", ModEntry.I18n.Get("cave.way.donate")));
        ways.Add(new("No", ModEntry.I18n.Get("cave.no")));
        location.createQuestionDialogue(ModEntry.I18n.Get("cave.way"), ways.ToArray(), (farmer, answer) =>
        {
            switch (answer)
            {
                case "Cave" when opened:
                    WarpIn(farmer);
                    break;
                case "Cave":
                    DelayedAction.functionAfterDelay(() => AskToOpen(location), 100); // after this box has closed
                    break;
                case "Tower":
                    DruidTower.Go(location, farmer, towerWarp);
                    break;
                case "Donate":
                    DelayedAction.functionAfterDelay(() => location.performAction(dropBox, farmer, new xTile.Dimensions.Location(DumpsterTiles[0].X, DumpsterTiles[0].Y)), 100);
                    break;
            }
        });
    }

    /// <summary>The first time: open the lid, then offer the hole in the back.</summary>
    private static void AskToOpen(GameLocation location)
    {
        Monitor.Log("Dumpster: asking to open it.", LogLevel.Debug);
        Response[] open = { new("Yes", ModEntry.I18n.Get("cave.open.yes")), new("No", ModEntry.I18n.Get("cave.no")) };
        location.createQuestionDialogue(ModEntry.I18n.Get("cave.open"), open, (farmer, answer) =>
        {
            if (answer != "Yes")
                return;
            farmer.mailReceived.Add(OpenedFlag);
            location.playSound("trashcanlid");
            ApplyDumpster(location);
            DelayedAction.functionAfterDelay(() =>
            {
                Response[] climb = { new("Yes", ModEntry.I18n.Get("cave.yes")), new("No", ModEntry.I18n.Get("cave.no")) };
                location.createQuestionDialogue(ModEntry.I18n.Get("cave.hole"), climb, (who2, answer2) =>
                {
                    if (answer2 == "Yes")
                        WarpIn(who2);
                });
            }, 400);
        });
    }

    /*********
    ** Inside
    *********/
    public static void OnWarped(GameLocation location)
    {
        if (location?.Name == "Railroad")
            ApplyDumpster(location);
        if (location?.Name != LocationName)
            return;
        Story.OnEnteredCave(Game1.player);
        CaveJunimos.OnEntered(); // GI-073: the three cave Junimos (assets/cave_junimos.json)
    }

    /*********
    ** GI-021: tips, from the journal and from the Junimos
    *********/
    private static string TipIndexKey => $"{ModEntry.ModId}/JournalPage";

    public static int TipCount
    {
        get
        {
            int count = 0;
            while (ModEntry.I18n.Get($"tip.{count + 1}").HasValue())
                count++;
            return count;
        }
    }

    /// <summary>The journal reads its next numbered tip each time, then starts again from the first.</summary>
    private static void ReadJournal(Farmer who)
    {
        int count = TipCount;
        if (count == 0)
            return;
        int page = who.modData.TryGetValue(TipIndexKey, out string raw) && int.TryParse(raw, out int p) ? p : 0;
        page = page % count + 1;
        who.modData[TipIndexKey] = page.ToString();
        Game1.playSound("shwip");
        Game1.drawObjectDialogue(ModEntry.I18n.Get("journal.page", new { page, count, tip = ModEntry.I18n.Get($"tip.{page}") }));
    }

    /// <summary>GI-073: talking to a cave Junimo (its own intros and tips).</summary>
    public static bool TryTalkToJunimo(GameLocation location, Vector2 tile, Farmer who)
    {
        if (CaveJunimos.TryTalk(location, tile, who))
            return true;
        return false;
    }

    /// <summary>2026-12-15: the minecart sparkles like a ransack spot for each player until they've taken its Module Remover.</summary>
    public static void DrawRemoverSparkle(SpriteBatch batch)
    {
        GameLocation location = Game1.currentLocation;
        if (location?.Name != LocationName || Game1.eventUp || Game1.player.mailReceived.Contains(ScraperFlag) || Data.ScraperSparkle == null || Data.ScraperSparkle.Length < 2)
            return;
        Sparkles.DrawMotes(batch, new Vector2(Data.ScraperSparkle[0], Data.ScraperSparkle[1]), Game1.currentGameTime.TotalGameTime.TotalMilliseconds, 1f);
    }

    private static void UseScraperTable(GameLocation location, Farmer who)
    {
        if (!who.mailReceived.Add(ScraperFlag))
        {
            Game1.drawObjectDialogue(ModEntry.I18n.Get("cave.scraper_gone"));
            return;
        }
        who.addItemByMenuIfNecessaryElseHoldUp(ItemRegistry.Create("(T)" + ItemManager.ScraperId));
        Game1.addHUDMessage(HUDMessage.ForCornerTextbox(ModEntry.I18n.Get("cave.scraper")));
    }

    /// <summary>The picker bench: hands out the basic picker, then raises it one tier at a time for bars of that tier (D-024). Challenges come later.</summary>
    private static void UseBench(GameLocation location, Farmer who)
    {
        Tier? current = ItemManager.GetPickerTier(who);
        if (current == null)
        {
            ItemManager.SetPickerTier(who, Tier.Default);
            who.holdUpItemThenMessage(ItemRegistry.Create(ItemManager.PickerId(Tier.Default)), showMessage: false);
            Game1.addHUDMessage(HUDMessage.ForCornerTextbox(ModEntry.I18n.Get("bench.take.power")));
            return;
        }
        bool maxed = current.Value >= Tier.Prismatic;
        Tier next = maxed ? Tier.Prismatic : current.Value + 1;
        string barId = next.GetBarId();
        int[] bars = ModEntry.Config.PickerBars;
        int count = Math.Max(1, bars != null && (int)next - 1 < bars.Length ? bars[(int)next - 1] : 5);
        // GI-047: the requirements screen; its big button upgrades the picker once everything is met (D-026 challenges, then the bars)
        // GI-055: pick which picker is switched on (the hand turns them off), and see what the next one needs
        Microsoft.Xna.Framework.Graphics.Texture2D pickers = Game1.content.Load<Microsoft.Xna.Framework.Graphics.Texture2D>(ItemManager.PickerTexture);
        var choices = new List<RequirementsMenu.Choice>
        {
            new(Game1.mouseCursors, Game1.getSourceRectForStandardTileSheet(Game1.mouseCursors, 2, 16, 16), ModEntry.I18n.Get("picker.choice.off"), true,
                () => ItemManager.GetActivePicker(who) == null, () => ItemManager.SetActivePicker(who, null))
        };
        foreach (Tier tier in Enum.GetValues<Tier>())
        {
            Tier t = tier;
            string name = t == Tier.Default ? ModEntry.I18n.Get("item.Picker.name_basic") : ModEntry.I18n.Get("item.Picker.name", new { tier = ModEntry.I18n.Get($"tier.{t}") });
            choices.Add(new(pickers, new Rectangle(16 * (int)t, 0, 16, 16), t <= current.Value ? name : name + "\n" + ModEntry.I18n.Get("picker.choice.locked"), t <= current.Value,
                () => ItemManager.GetActivePicker(who) == t, () => ItemManager.SetActivePicker(who, t), Picker: t));
        }
        string note = maxed ? ModEntry.I18n.Get("requirements.picker.max") : ModEntry.I18n.Get("requirements.picker.note", new { tier = ModEntry.I18n.Get($"tier.{current.Value}") });
        Game1.activeClickableMenu = new RequirementsMenu(
            maxed ? ModEntry.I18n.Get("requirements.picker.title.all") : ModEntry.I18n.Get("requirements.picker.title", new { tier = ModEntry.I18n.Get($"tier.{next}") }), note,
            maxed ? ModEntry.I18n.Get("requirements.picker.button.max") : ModEntry.I18n.Get("requirements.picker.button"),
            () => maxed ? new List<RequirementsMenu.Requirement>() : ModEntry.Skill.PickerRequirements(who, next), () => Upgrade(who), choices, canPress: !maxed);

        void Upgrade(Farmer farmer)
        {
            if (farmer.Items.CountId("(O)" + barId) < count)
                return;
            farmer.Items.ReduceId("(O)" + barId, count);
            ItemManager.SetPickerTier(farmer, next);
            farmer.holdUpItemThenMessage(ItemRegistry.Create(ItemManager.PickerId(next)), showMessage: false);
            location.playSound("clank");
            DelayedAction.playSoundAfterDelay("discoverMineral", 300);
            Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get("bench.done", new { tier = ModEntry.I18n.Get($"tier.{next}") }), HUDMessage.achievement_type));
        }
    }
}
