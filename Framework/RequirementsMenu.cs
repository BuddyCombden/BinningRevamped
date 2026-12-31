using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace BinningRevamped.Framework;

/// <summary>GI-047: a mastery-style screen listing what something needs (progress X/Y, green when met, red when not) with one big button that works once everything is met.</summary>
public class RequirementsMenu : IClickableMenu
{
    public sealed record Requirement(string Label, int Have, int Goal)
    {
        public bool Met => this.Have >= this.Goal;
    }

    /// <summary>GI-055: something to pick from a row of icons (the hand and the pickers).</summary>
    public sealed record Choice(Texture2D Texture, Rectangle Source, string Hover, bool Available, Func<bool> IsActive, Action Select, Tier? Picker = null);

    private readonly List<Choice> Choices;
    private readonly List<Rectangle> ChoiceBounds = new();
    private readonly bool CanPress;
    private string HoverText;
    private Tier? HoverPicker;
    private readonly string Title, Note, ButtonText;
    private readonly Func<List<Requirement>> GetRequirements;
    private readonly Action OnPress;
    private List<Requirement> Requirements;
    private readonly Rectangle Button;
    private bool Hovering;

    private static readonly Color MetColor = new(46, 124, 26), UnmetColor = new(170, 32, 32);

    public RequirementsMenu(string title, string note, string buttonText, Func<List<Requirement>> requirements, Action onPress, List<Choice> choices = null, bool canPress = true)
        : base(Game1.uiViewport.Width / 2 - 400, Game1.uiViewport.Height / 2 - 300, 800, 600, showUpperRightCloseButton: true)
    {
        this.Choices = choices ?? new List<Choice>();
        this.CanPress = canPress;
        this.Title = title;
        this.Note = note;
        this.ButtonText = buttonText;
        this.GetRequirements = requirements;
        this.OnPress = onPress;
        this.Requirements = requirements();
        int rows = this.Requirements.Count + (string.IsNullOrEmpty(note) ? 0 : 2);
        this.height = Math.Max(420, 260 + rows * 44 + 120 + (this.Choices.Count > 0 ? 100 : 0));
        this.yPositionOnScreen = Game1.uiViewport.Height / 2 - this.height / 2;
        this.initializeUpperRightCloseButton();
        this.Button = new Rectangle(this.xPositionOnScreen + this.width / 2 - 180, this.yPositionOnScreen + this.height - 130, 360, 88);
        int size = 72, gap = 12, left = this.xPositionOnScreen + this.width / 2 - (this.Choices.Count * (size + gap) - gap) / 2;
        for (int i = 0; i < this.Choices.Count; i++)
            this.ChoiceBounds.Add(new Rectangle(left + i * (size + gap), this.yPositionOnScreen + 110, size, size));
        Game1.playSound("bigSelect");
    }

    private bool AllMet => this.CanPress && this.Requirements.All(r => r.Met);

    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        base.receiveLeftClick(x, y, playSound);
        for (int i = 0; i < this.ChoiceBounds.Count; i++)
        {
            if (!this.ChoiceBounds[i].Contains(x, y))
                continue;
            if (this.Choices[i].Available)
            {
                this.Choices[i].Select();
                Game1.playSound("smallSelect");
            }
            else
                Game1.playSound("cancel");
            return;
        }
        if (!this.Button.Contains(x, y))
            return;
        if (!this.AllMet)
        {
            Game1.playSound("cancel");
            return;
        }
        this.exitThisMenu(playSound: false);
        this.OnPress();
    }

    public override void performHoverAction(int x, int y)
    {
        base.performHoverAction(x, y);
        this.Hovering = this.Button.Contains(x, y);
        this.HoverText = null;
        this.HoverPicker = null;
        for (int i = 0; i < this.ChoiceBounds.Count; i++)
            if (this.ChoiceBounds[i].Contains(x, y))
            {
                this.HoverText = this.Choices[i].Hover;
                this.HoverPicker = this.Choices[i].Picker;
            }
    }

    public override void update(GameTime time)
    {
        base.update(time);
        this.Requirements = this.GetRequirements(); // live: an item picked up while open counts
    }

    public override void draw(SpriteBatch b)
    {
        b.Draw(Game1.fadeToBlackRect, Game1.graphics.GraphicsDevice.Viewport.Bounds, Color.Black * 0.6f);
        drawTextureBox(b, Game1.mouseCursors_1_6, new Rectangle(1, 85, 21, 21), this.xPositionOnScreen, this.yPositionOnScreen, this.width, this.height, Color.White, 4f);
        SpriteText.drawStringHorizontallyCenteredAt(b, this.Title, this.xPositionOnScreen + this.width / 2, this.yPositionOnScreen + 40);

        int y = this.yPositionOnScreen + 130;
        if (this.Choices.Count > 0)
        {
            for (int i = 0; i < this.Choices.Count; i++)
            {
                Choice choice = this.Choices[i];
                Rectangle at = this.ChoiceBounds[i];
                bool active = choice.IsActive();
                // the active one sits in a lit box; ones you don't have yet are dark
                drawTextureBox(b, Game1.mouseCursors, new Rectangle(384, 396, 15, 15), at.X - 6, at.Y - 6, at.Width + 12, at.Height + 12, active ? Color.White : Color.White * 0.35f, 4f, drawShadow: false);
                b.Draw(choice.Texture, new Rectangle(at.X + 4, at.Y + 4, at.Width - 8, at.Height - 8), choice.Source, choice.Available ? Color.White : Color.Black * 0.45f);
            }
            y += 100;
        }
        if (!string.IsNullOrEmpty(this.Note))
        {
            string wrapped = Game1.parseText(this.Note, Game1.smallFont, this.width - 144);
            Utility.drawTextWithShadow(b, wrapped, Game1.smallFont, new Vector2(this.xPositionOnScreen + 72, y), Game1.textColor);
            y += (int)Game1.smallFont.MeasureString(wrapped).Y + 24;
        }
        foreach (Requirement requirement in this.Requirements)
        {
            Color color = requirement.Met ? MetColor : UnmetColor;
            Utility.drawTextWithShadow(b, requirement.Label, Game1.smallFont, new Vector2(this.xPositionOnScreen + 72, y), Game1.textColor);
            string progress = requirement.Goal == 1 && requirement.Have <= 1
                ? ModEntry.I18n.Get(requirement.Met ? "requirements.done" : "requirements.not_done")
                : $"{Math.Min(requirement.Have, requirement.Goal):N0}/{requirement.Goal:N0}";
            Vector2 size = Game1.smallFont.MeasureString(progress);
            Utility.drawTextWithShadow(b, progress, Game1.smallFont, new Vector2(this.xPositionOnScreen + this.width - 72 - size.X, y), color);
            y += 44;
        }

        // the big button: dimmed until everything is met
        bool ready = this.AllMet;
        Color tint = ready ? (this.Hovering ? Color.Wheat : Color.White) : Color.Gray * 0.8f;
        drawTextureBox(b, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), this.Button.X, this.Button.Y, this.Button.Width, this.Button.Height, tint, 4f, drawShadow: ready);
        SpriteText.drawStringHorizontallyCenteredAt(b, this.ButtonText, this.Button.Center.X, this.Button.Y + this.Button.Height / 2 - 24, alpha: ready ? 1f : 0.5f);

        base.draw(b);
        if (this.HoverPicker is Tier picker)
        {
            string[] lines = (this.HoverText ?? "").Split('\n', 2);
            PickerTooltip.Draw(b, picker, lines[0], lines.Length > 1 ? lines[1] : ItemManager.PickerDescription(picker)); // GI-074
        }
        else if (!string.IsNullOrEmpty(this.HoverText))
            drawHoverText(b, this.HoverText, Game1.smallFont);
        this.drawMouse(b);
    }
}
