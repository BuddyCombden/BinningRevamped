using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace BinningRevamped.Framework;

/// <summary>GI-039: the counters behind the statistics wall, and what each row shows.</summary>
public static class Statistics
{
    private static SkillManager Skill => ModEntry.Skill;

    /*********
    ** Counting
    *********/
    /// <summary>GI-067: the pillage counters carry over to their ransack names once.</summary>
    public static void MigrateNames(Farmer who)
    {
        if (who == null)
            return;
        foreach ((string from, string to) in new[] { ("Pillaged", "Ransacked"), ("PillageItems", "RansackItems") })
        {
            int old = Skill.GetStat(who, from);
            if (old <= 0)
                continue;
            Skill.AddStat(who, to, old);
            Skill.SetStat(who, from, 0);
        }
    }

    /// <summary>Count finds by rarity and trash, from any source ("Can", "Pile" or "Ransack").</summary>
    public static void RecordFinds(Farmer who, IEnumerable<StoredItem> items, string source)
    {
        if (who == null || items == null)
            return;
        int count = 0;
        foreach (StoredItem item in items)
        {
            if (item == null)
                continue;
            count++;
            Skill.AddStat(who, $"Rarity{Math.Clamp(item.Rarity, 0, 4)}", 1);
            if (ItemRegistry.GetData(item.ItemId)?.Category == StardewValley.Object.junkCategory)
                Skill.AddStat(who, "TrashItems", 1);
        }
        if (source == "Can")
            Skill.AddStat(who, "CanItems", count);
        else if (source == "Ransack")
            Skill.AddStat(who, "RansackItems", count);
    }

    /// <summary>Items garbage day took away, kept for the whole farm on the host.</summary>
    public static void RecordLost(int count)
    {
        if (count > 0 && Context.IsMainPlayer)
            Skill.AddStat(Game1.MasterPlayer, "LostToGarbageDay", count);
    }

    /// <summary>Remember each piece of trash clothing the player has held, at its best tier.</summary>
    public static void RecordClothes(Farmer who, IEnumerable<Item> items)
    {
        if (who == null || items == null)
            return;
        foreach (Item item in items)
        {
            if (Outfit.Identify(item) is (int piece, Tier tier) && Skill.GetStat(who, $"Clothes{piece}") < (int)tier + 1)
                Skill.SetStat(who, $"Clothes{piece}", (int)tier + 1);
        }
    }

    public static void ScanClothes(Farmer who)
    {
        if (who == null)
            return;
        RecordClothes(who, who.Items.Where(p => p != null));
        RecordClothes(who, new Item[] { who.hat.Value, who.shirtItem.Value, who.pantsItem.Value, who.boots.Value });
    }

    /*********
    ** Reading
    *********/
    public static int CansSearched(Farmer who) => Enumerable.Range(0, TierExtensions.Count).Sum(t => Skill.GetStat(who, $"Cans{t}"));

    /// <summary>Cans in the save carrying modules, and how many modules in all.</summary>
    public static (int Cans, int Modules) Upgrades()
    {
        int cans = 0, modules = 0;
        foreach (BinInfo info in ModEntry.Bins.Known.Values)
        {
            BinState state = ModEntry.Bins.PeekState(info.Id);
            if (info.CustomArt || state == null || state.UpgradedTier < 0)
                continue;
            int fitted = Math.Max(0, Math.Min(state.UpgradedTier, TierExtensions.Count - 1) - (int)info.NativeTier);
            if (fitted > 0)
            {
                cans++;
                modules += fitted;
            }
        }
        return (cans, modules);
    }

    /// <summary>Trash cans the player has crafted (the game counts each recipe's crafts).</summary>
    public static int CansBuilt(Farmer who)
        => who.craftingRecipes.Pairs.Where(p => p.Key.EndsWith("TrashBin", StringComparison.OrdinalIgnoreCase)).Sum(p => p.Value);

    /// <summary>GI-061: past level 10, "Max" when levels 11-20 are off, "Awaiting Mastery" until the ceremony, then the real figure.</summary>
    public static string XpToNext(Farmer who)
    {
        int level = Skill.GetLevel(who);
        if (level >= 20 || (level >= 10 && !Skill.PrestigeAvailable))
            return Colour(ModEntry.I18n.Get("stats.value.max"), "#012600");
        if (level >= 10 && !Skill.HasPrestiged(who))
            return Colour(ModEntry.I18n.Get("stats.value.awaiting"), "#1C4C39");
        if (level >= 10 && !Skill.NativePrestige)
        {
            int step = Math.Max(1, ModEntry.Config.ExperiencePerPrestigeLevel);
            return Math.Max(0, step * (level - 9) - Skill.GetPrestigeExperience(who)).ToString("N0");
        }
        int[] curve = SpaceCore.Skills.GetSkill(Skill.SkillId)?.ExperienceCurve;
        if (level >= 10 && Skill.NativePrestige && curve != null && curve.Length >= 10)
        {
            // BR-228: Walk of Life's levels 11 to 20, each ExpPerPrestigeLevel past level 10
            int total = SpaceCore.Skills.GetExperienceFor(who, Skill.SkillId);
            return Math.Max(0, curve[9] + (level - 9) * WolExpPerLevel() - total).ToString("N0");
        }
        if (curve == null || level >= curve.Length)
            return Colour(ModEntry.I18n.Get("stats.value.max"), "#012600");
        return Math.Max(0, curve[level] - Skill.GetBaseExperience(who)).ToString("N0");
    }

    /// <summary>GI-061: text in a colour, for the stats screen's markup ("brown" is the game's usual text colour).</summary>
    public static string Colour(string text, string colour) => string.IsNullOrEmpty(colour) || string.IsNullOrEmpty(text) ? text : $"[{colour}]{text}[/]";

    /// <summary>Colour the first whole-word match of <paramref name="word"/> in a label (left alone if a translation has no such word).</summary>
    private static string ColourWord(string label, string word, string colour)
    {
        var match = System.Text.RegularExpressions.Regex.Match(label, $@"\b{System.Text.RegularExpressions.Regex.Escape(word)}\b");
        return match.Success ? label.Substring(0, match.Index) + Colour(word, colour) + label.Substring(match.Index + word.Length) : label;
    }

    /// <summary>GI-061: the trash can colours, also used for the picker and clothing set.</summary>
    public static string TierColour(Tier tier) => tier switch
    {
        Tier.Copper => "#C96618", Tier.Iron => "#7F5838", Tier.Gold => "#BF9713", Tier.Iridium => "#552197",
        Tier.Radioactive => "#00BF00", Tier.Prismatic => "#B20088", _ => null
    };

    private static int? WolStep;

    /// <summary>Walk of Life's ExpPerPrestigeLevel, read from its config (5000 if it can't be read).</summary>
    private static int WolExpPerLevel()
    {
        if (WolStep is int known)
            return known;
        int step = 5000;
        try
        {
            var info = ModEntry.Instance.Helper.ModRegistry.Get("DaLion.Professions");
            string dir = info?.GetType().GetProperty("DirectoryPath")?.GetValue(info) as string;
            string path = dir != null ? System.IO.Path.Combine(dir, "config.json") : null;
            if (path != null && System.IO.File.Exists(path))
            {
                var json = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(path));
                if (json["ExpPerPrestigeLevel"] is Newtonsoft.Json.Linq.JToken token && (int)token is int v && v > 0)
                    step = v;
            }
        }
        catch { }
        WolStep = step;
        return step;
    }

    private static string TierName(Tier tier) => ModEntry.I18n.Get($"tier.{tier}");

    /// <summary>One row: its icon, label and value (label and value may hold colour markup).</summary>
    public readonly record struct StatRow(Texture2D Texture, Rectangle Source, string Label, string Value);

    /// <summary>The rows of one section, as pages (GI-039's order; GI-061 icons and colours).</summary>
    public static List<List<StatRow>> Section(int section, Farmer who)
    {
        Texture2D icons = Game1.content.Load<Texture2D>($"Mods\\{ModEntry.ModId}\\StatsIcons");
        List<List<StatRow>> pages = new() { new() };
        // the sheet is a grid of 16x16 icons, numbered from row 1, column 1
        Rectangle Cell(int row, int col) => new((col - 1) * 16, (row - 1) * 16, 16, 16);
        void RowAt(Texture2D texture, Rectangle source, string label, object value) => pages[^1].Add(new StatRow(texture, source, label, value?.ToString() ?? ""));
        void Row(int r, int c, string key, object value, object tokens = null) => RowAt(icons, Cell(r, c), ModEntry.I18n.Get($"stats.{key}", tokens), value);
        void Page() => pages.Add(new());
        string N(int value) => value.ToString("N0");
        string Word(string key, string word, string colour) => ColourWord(ModEntry.I18n.Get($"stats.{key}"), word, colour);
        (int upgradedCans, int modules) = Upgrades();
        string containers = Word("ransacked", ModEntry.I18n.Get("stats.word.containers"), "brown");

        switch (section)
        {
            case 0:
                Row(4, 1, "level", Skill.GetLevel(who));
                Row(4, 2, "xp_next", XpToNext(who));
                Row(1, 5, "cans_searched", N(CansSearched(who)));
                Row(1, 6, "can_finds", N(Skill.GetStat(who, "CanItems")));
                Row(1, 7, "caught", N(Skill.GetStat(who, "Caught")));
                Row(2, 12, "piles", N(Skill.GetStat(who, "Piles")));
                Row(2, 11, "modules", N(modules));
                break;
            case 1:
                foreach (Tier tier in Enum.GetValues<Tier>())
                {
                    string name = tier == Tier.Default ? ModEntry.I18n.Get("stats.normal") : TierName(tier);
                    RowAt(icons, Cell(2, 1 + (int)tier), ModEntry.I18n.Get("stats.tier_searched", new { tier = Colour(name, TierColour(tier)) }), N(Skill.GetStat(who, $"Cans{(int)tier}")));
                }
                RowAt(icons, Cell(2, 8), containers, N(Skill.GetStat(who, "Ransacked")));
                Page();
                Row(2, 9, "built", N(CansBuilt(who)));
                Row(2, 10, "upgraded", N(upgradedCans));
                Row(2, 11, "modules", N(modules));
                Row(2, 12, "piles", N(Skill.GetStat(who, "Piles")));
                break;
            case 2:
                Row(3, 1, "items", N(Skill.GetStat(who, "Items") + Skill.GetStat(who, "RansackItems")));
                RowAt(icons, Cell(3, 2), Word("trash", ModEntry.I18n.Get("stats.word.trash"), "#31353F"), N(Skill.GetStat(who, "TrashItems")));
                RowAt(icons, Cell(3, 3), Word("uncommon", ModEntry.I18n.Get("stats.word.uncommon"), "#2F2F33"), N(Skill.GetStat(who, "Rarity1")));
                RowAt(icons, Cell(3, 4), Word("rare", ModEntry.I18n.Get("stats.word.rare"), "#7F5838"), N(Skill.GetStat(who, "Rarity2")));
                RowAt(icons, Cell(3, 5), Word("epic", ModEntry.I18n.Get("stats.word.epic"), "#BF9713"), N(Skill.GetStat(who, "Rarity3")));
                RowAt(icons, Cell(3, 6), Word("legendary", ModEntry.I18n.Get("stats.word.legendary"), "#552197"), N(Skill.GetStat(who, "Rarity4")));
                RowAt(icons, Cell(2, 8), containers, N(Skill.GetStat(who, "Ransacked")));
                Row(3, 8, "ransack_items", N(Skill.GetStat(who, "RansackItems")));
                Row(3, 7, "lost", N(Skill.GetStat(Game1.MasterPlayer, "LostToGarbageDay"))); // GI-074: at the bottom of the page
                break;
            default:
                Row(4, 1, "level", Skill.GetLevel(who));
                Row(4, 2, "xp_next", XpToNext(who));
                string mastery = Skill.HasPrestiged(who) ? Colour(ModEntry.I18n.Get("stats.value.achieved"), "#1C4C39")
                    : ModEntry.I18n.Get(Skill.GetLevel(who) >= 10 ? "stats.value.challenges" : "stats.value.levelup");
                Row(4, 4, "ceremony", mastery);
                Row(4, 3, "professions", $"{SkillManager.BaseKeys.Count(p => Skill.Has(who, p))}/6");
                if (ItemManager.GetPickerTier(who) is Tier picker)
                {
                    var data = ItemRegistry.GetDataOrErrorItem("(O)" + ItemManager.PickerId(picker));
                    RowAt(data.GetTexture(), data.GetSourceRect(), ModEntry.I18n.Get("stats.picker"), Colour(TierName(picker), TierColour(picker)));
                }
                else
                    RowAt(icons, Cell(2, 1), ModEntry.I18n.Get("stats.picker"), ModEntry.I18n.Get("stats.value.none"));
                int[] clothes = Enumerable.Range(0, 4).Select(p => Skill.GetStat(who, $"Clothes{p}")).ToArray();
                Row(4, 5, "clothes", $"{clothes.Count(p => p > 0)}/4");
                Tier setTier = clothes.All(p => p > 0) ? (Tier)(clothes.Min() - 1) : Tier.Default;
                var boots = ItemRegistry.GetDataOrErrorItem(Outfit.BootsQualified(setTier));
                RowAt(boots.GetTexture(), boots.GetSourceRect(), ModEntry.I18n.Get("stats.set_tier"), clothes.All(p => p > 0) ? Colour(TierName(setTier), TierColour(setTier)) : ModEntry.I18n.Get("stats.value.none"));
                break;
        }
        return pages;
    }
}

/// <summary>GI-039: the statistics wall, a mastery-style screen with a button per section and pages of rows.</summary>
public class StatsMenu : IClickableMenu
{
    private const int Sections = 4;
    private readonly List<ClickableTextureComponent> Tabs = new();
    private readonly ClickableTextureComponent Back, Forward;
    private readonly Texture2D Icons;
    private int Section, Page;
    private List<List<Statistics.StatRow>> Pages;

    public static bool IsOpen => Game1.activeClickableMenu is StatsMenu;

    /// <summary>BR-224: the text colour chosen in the config.</summary>
    private static Color TextColor => (ModEntry.Config.StatsTextColor ?? "Black") switch
    {
        "Cream" => new Color(255, 246, 214),
        "White" => Color.White,
        "Black" => new Color(30, 30, 30),
        _ => Game1.textColor
    };

    public StatsMenu()
        : base(Game1.uiViewport.Width / 2 - 440, Game1.uiViewport.Height / 2 - 330, 880, 660, showUpperRightCloseButton: true)
    {
        this.Icons = Game1.content.Load<Texture2D>($"Mods\\{ModEntry.ModId}\\StatsIcons");
        for (int i = 0; i < Sections; i++)
        {
            this.Tabs.Add(new ClickableTextureComponent($"section{i}", new Rectangle(this.xPositionOnScreen + this.width / 2 - Sections * 48 + i * 96 + 8, this.yPositionOnScreen + 110, 80, 80), null,
                ModEntry.I18n.Get($"stats.section.{i}"), this.Icons, new Rectangle(i * 16, 0, 16, 16), 5f) { myID = 100 + i });
        }
        this.Back = new ClickableTextureComponent(new Rectangle(this.xPositionOnScreen + 48, this.yPositionOnScreen + this.height - 80, 48, 44), Game1.mouseCursors, new Rectangle(352, 495, 12, 11), 4f) { myID = 200 };
        this.Forward = new ClickableTextureComponent(new Rectangle(this.xPositionOnScreen + this.width - 96, this.yPositionOnScreen + this.height - 80, 48, 44), Game1.mouseCursors, new Rectangle(365, 495, 12, 11), 4f) { myID = 201 };
        this.Select(0);
        Game1.playSound("bigSelect");
    }

    private void Select(int section)
    {
        this.Section = section;
        this.Page = 0;
        this.Pages = Statistics.Section(section, Game1.player);
    }

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        base.receiveLeftClick(x, y, playSound);
        for (int i = 0; i < this.Tabs.Count; i++)
        {
            if (this.Tabs[i].containsPoint(x, y) && i != this.Section)
            {
                this.Select(i);
                Game1.playSound("smallSelect");
                return;
            }
        }
        if (this.Page > 0 && this.Back.containsPoint(x, y))
        {
            this.Page--;
            Game1.playSound("shwip");
        }
        else if (this.Page < this.Pages.Count - 1 && this.Forward.containsPoint(x, y))
        {
            this.Page++;
            Game1.playSound("shwip");
        }
    }

    public override void performHoverAction(int x, int y)
    {
        base.performHoverAction(x, y);
        foreach (ClickableTextureComponent tab in this.Tabs)
            tab.tryHover(x, y, 0.25f);
        this.Back.tryHover(x, y);
        this.Forward.tryHover(x, y);
    }

    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.fadeToBlackRect, Game1.graphics.GraphicsDevice.Viewport.Bounds, Color.Black * 0.6f);
        // the grey stone box the mastery screens use
        drawTextureBox(b, Game1.mouseCursors_1_6, new Rectangle(1, 85, 21, 21), this.xPositionOnScreen, this.yPositionOnScreen, this.width, this.height, Color.White, 4f);
        SpriteText.drawStringHorizontallyCenteredAt(b, ModEntry.I18n.Get("stats.title"), this.xPositionOnScreen + this.width / 2, this.yPositionOnScreen + 40);

        for (int i = 0; i < this.Tabs.Count; i++)
        {
            ClickableTextureComponent tab = this.Tabs[i];
            if (i == this.Section)
            {
                // GI-061: a plain frame around the chosen section
                Rectangle r = new(tab.bounds.X - 6, tab.bounds.Y - 6, tab.bounds.Width + 12, tab.bounds.Height + 12);
                b.Draw(Game1.staminaRect, r, new Color(255, 246, 214) * 0.25f);
                foreach (Rectangle edge in new[] { new Rectangle(r.X, r.Y, r.Width, 4), new Rectangle(r.X, r.Bottom - 4, r.Width, 4), new Rectangle(r.X, r.Y, 4, r.Height), new Rectangle(r.Right - 4, r.Y, 4, r.Height) })
                    b.Draw(Game1.staminaRect, edge, new Color(255, 246, 214));
            }
            tab.draw(b, i == this.Section ? Color.White : Color.White * 0.6f, 0.9f);
        }
        DrawText(b, ModEntry.I18n.Get($"stats.section.{this.Section}"), Game1.dialogueFont, new Vector2(this.xPositionOnScreen + this.width / 2 - Game1.dialogueFont.MeasureString(ModEntry.I18n.Get($"stats.section.{this.Section}")).X / 2, this.yPositionOnScreen + 210), TextColor);

        int y = this.yPositionOnScreen + 262;
        foreach (Statistics.StatRow row in this.Pages[this.Page])
        {
            // GI-061: the row's icon, then its label and value, each of which may colour single words
            if (row.Texture != null)
            {
                float scale = 32f / Math.Max(row.Source.Width, row.Source.Height);
                b.Draw(row.Texture, new Vector2(this.xPositionOnScreen + 56, y - 2), row.Source, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0.9f);
            }
            DrawMarkup(b, row.Label, this.xPositionOnScreen + 100, y);
            DrawMarkup(b, row.Value, this.xPositionOnScreen + this.width - 72 - (int)MeasureMarkup(row.Value), y);
            y += 38;
        }
        if (this.Pages.Count > 1)
        {
            string page = $"{this.Page + 1}/{this.Pages.Count}";
            DrawText(b, page, Game1.smallFont, new Vector2(this.xPositionOnScreen + this.width / 2 - Game1.smallFont.MeasureString(page).X / 2, this.yPositionOnScreen + this.height - 72), TextColor);
            if (this.Page > 0)
                this.Back.draw(b);
            if (this.Page < this.Pages.Count - 1)
                this.Forward.draw(b);
        }
        base.draw(b);
        foreach (ClickableTextureComponent tab in this.Tabs)
        {
            if (tab.containsPoint(Game1.getMouseX(), Game1.getMouseY()))
                drawHoverText(b, tab.hoverText, Game1.smallFont);
        }
        this.drawMouse(b);
    }

    /*********
    ** GI-061: coloured words
    *********/
    private static readonly System.Text.RegularExpressions.Regex Markup = new(@"\[(#[0-9A-Fa-f]{6}|brown)\](.*?)\[/\]");

    private static IEnumerable<(string Text, Color Colour)> Segments(string text)
    {
        int at = 0;
        foreach (System.Text.RegularExpressions.Match m in Markup.Matches(text ?? ""))
        {
            if (m.Index > at)
                yield return (text.Substring(at, m.Index - at), TextColor);
            yield return (m.Groups[2].Value, ParseColour(m.Groups[1].Value));
            at = m.Index + m.Length;
        }
        if (text != null && at < text.Length)
            yield return (text.Substring(at), TextColor);
    }

    private static Color ParseColour(string value)
    {
        if (value == "brown")
            return Game1.textColor;
        uint rgb = Convert.ToUInt32(value.Substring(1), 16);
        return new Color((int)(rgb >> 16) & 0xFF, (int)(rgb >> 8) & 0xFF, (int)rgb & 0xFF);
    }

    private static float MeasureMarkup(string text) => Segments(text).Sum(p => Game1.smallFont.MeasureString(p.Text).X);

    private static void DrawMarkup(SpriteBatch b, string text, int x, int y)
    {
        float at = x;
        foreach ((string part, Color colour) in Segments(text))
        {
            DrawText(b, part, Game1.smallFont, new Vector2(at, y), colour);
            at += Game1.smallFont.MeasureString(part).X;
        }
    }

    /// <summary>
    /// GI-074: plain text in the chosen colour with a soft grey shadow; coloured words with a much darker shadow of their own colour
    /// (the game's default shadow is a yellow-orange).
    /// </summary>
    private static void DrawText(SpriteBatch b, string text, SpriteFont font, Vector2 position, Color colour)
    {
        Color shadow = colour == TextColor
            ? (TextColor.R + TextColor.G + TextColor.B < 300 ? new Color(150, 150, 150) * 0.55f : new Color(40, 40, 40) * 0.6f)
            : RarityText.ShadowFor(colour);
        Utility.drawTextWithColoredShadow(b, text, font, position, colour, shadow);
    }
}
