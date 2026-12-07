using Godot;

namespace Riverborn.UI;

/// <summary>Minimal HUD (brief §8): objective, stamina, rhythm pips, speed, a hint line, and the controls.</summary>
public partial class Hud : CanvasLayer
{
    private Label _objective = null!, _status = null!, _hint = null!, _help = null!, _panel = null!, _prompt = null!, _meterLabel = null!;
    private Control _meter = null!;
    private ColorRect _meterFill = null!, _meterZone = null!;
    private const float MeterW = 320, MeterH = 16;
    private ProgressBar _stamina = null!;
    private readonly ColorRect[] _pips = new ColorRect[4];
    private double _hintLeft;

    public override void _Ready()
    {
        var box = new VBoxContainer { Position = new Vector2(18, 14) };
        AddChild(box);
        _objective = MakeLabel(20);
        box.AddChild(_objective);
        var row = new HBoxContainer();
        box.AddChild(row);
        row.AddChild(MakeLabel(15, "Stamina "));
        _stamina = new ProgressBar { MinValue = 0, MaxValue = 1, CustomMinimumSize = new Vector2(180, 14), ShowPercentage = false };
        row.AddChild(_stamina);
        row.AddChild(MakeLabel(15, "   Rhythm "));
        for (int i = 0; i < 4; i++)
        {
            _pips[i] = new ColorRect { CustomMinimumSize = new Vector2(14, 14), Color = new Color(1, 1, 1, 0.2f) };
            row.AddChild(_pips[i]);
            row.AddChild(new Control { CustomMinimumSize = new Vector2(4, 0) });
        }
        _status = MakeLabel(15);
        box.AddChild(_status);
        _panel = MakeLabel(15);
        box.AddChild(_panel);

        // What Kito is looking at, above the hint line.
        _prompt = MakeLabel(16);
        _prompt.HorizontalAlignment = HorizontalAlignment.Center;
        _prompt.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _prompt.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _prompt.Position = new Vector2(-450, -190);
        _prompt.Size = new Vector2(900, 44);
        AddChild(_prompt);

        // The swing / strain meter: a bar with its gold zone.
        _meter = new Control { Visible = false };
        _meter.SetAnchorsPreset(Control.LayoutPreset.Center);
        _meter.Position = new Vector2(-MeterW / 2, 120);
        AddChild(_meter);
        _meter.AddChild(new ColorRect { Size = new Vector2(MeterW, MeterH), Color = new Color(0, 0, 0, 0.45f) });
        _meterZone = new ColorRect { Size = new Vector2(10, MeterH), Color = new Color(1.0f, 0.78f, 0.25f, 0.55f) };
        _meter.AddChild(_meterZone);
        _meterFill = new ColorRect { Size = new Vector2(0, MeterH - 6), Position = new Vector2(0, 3), Color = new Color(1, 1, 1, 0.9f) };
        _meter.AddChild(_meterFill);
        _meterLabel = MakeLabel(15);
        _meterLabel.Position = new Vector2(0, -24);
        _meter.AddChild(_meterLabel);

        _hint = MakeLabel(19);
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.VerticalAlignment = VerticalAlignment.Bottom;
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hint.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _hint.Position = new Vector2(-460, -130);
        _hint.Size = new Vector2(920, 70);
        AddChild(_hint);

        _help = MakeLabel(14, "A / D or mouse buttons: stroke (alternate; hold to sweep) · S back · Q pole · E hold the bank · click: mouse look · Esc: release mouse · H: hide");
        _help.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _help.Position = new Vector2(18, -34);
        AddChild(_help);
    }

    private static Label MakeLabel(int size, string text = "")
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        l.AddThemeConstantOverride("outline_size", 6);
        return l;
    }

    private PanelContainer? _card;

    /// <summary>A card in the middle of the screen (a commission, the elder's verdict). Enter or Space closes it.</summary>
    public void Card(string title, string body, string footer = "Enter: continue")
    {
        _card?.QueueFree();
        _card = new PanelContainer();
        var style = new StyleBoxFlat { BgColor = new Color(0.16f, 0.11f, 0.07f, 0.93f), BorderColor = new Color(0.78f, 0.55f, 0.25f), ContentMarginLeft = 28, ContentMarginRight = 28, ContentMarginTop = 22, ContentMarginBottom = 22 };
        style.SetBorderWidthAll(3); style.SetCornerRadiusAll(8);
        _card.AddThemeStyleboxOverride("panel", style);
        _card.SetAnchorsPreset(Control.LayoutPreset.Center);
        _card.CustomMinimumSize = new Vector2(640, 0);
        _card.Position = new Vector2(-320, -170);
        var v = new VBoxContainer();
        _card.AddChild(v);
        var t = MakeLabel(26, title); t.AddThemeColorOverride("font_color", new Color(1.0f, 0.82f, 0.45f));
        v.AddChild(t);
        var b = MakeLabel(18, body); b.AutowrapMode = TextServer.AutowrapMode.WordSmart; b.CustomMinimumSize = new Vector2(584, 0);
        v.AddChild(b);
        var f = MakeLabel(14, footer); f.Modulate = new Color(1, 1, 1, 0.7f);
        v.AddChild(f);
        AddChild(_card);
    }

    public bool CardOpen => _card != null && IsInstanceValid(_card);

    public override void _UnhandledInput(InputEvent e)
    {
        if (CardOpen && e is InputEventKey { Pressed: true, Echo: false } k && k.PhysicalKeycode is Key.Enter or Key.KpEnter or Key.Space)
        {
            _card!.QueueFree(); _card = null;
            GetViewport().SetInputAsHandled();
        }
    }

    public void SetObjective(string text) => _objective.Text = text;
    public void SetStatus(string text) => _status.Text = text;
    public void ToggleHelp() => _help.Visible = !_help.Visible;
    public void SetPanel(string text) => _panel.Text = text;
    public void SetPrompt(string text) => _prompt.Text = text;
    public void SetHelp(string text) => _help.Text = text;

    /// <summary>Show a meter (0..1 value, gold zone) or hide it with null.</summary>
    public void Meter(float? value, float zoneFrom = 0, float zoneTo = 0, string label = "")
    {
        _meter.Visible = value != null;
        if (value is not float v) return;
        _meterFill.Size = new Vector2(MeterW * Mathf.Clamp(v, 0, 1.1f) / 1.1f, MeterH - 6);
        _meterZone.Position = new Vector2(MeterW * zoneFrom / 1.1f, 0);
        _meterZone.Size = new Vector2(MeterW * (zoneTo - zoneFrom) / 1.1f, MeterH);
        _meterLabel.Text = label;
    }

    public void SetStamina(float s, int streak)
    {
        _stamina.Value = s;
        _stamina.Modulate = s < 0.25f ? new Color(1, 0.5f, 0.4f) : Colors.White;
        for (int i = 0; i < 4; i++) _pips[i].Color = i < streak ? new Color(1.0f, 0.62f, 0.2f) : new Color(1, 1, 1, 0.2f);
    }

    public void Hint(string text, double seconds = 4)
    {
        _hint.Text = text;
        _hintLeft = seconds;
    }

    public override void _Process(double delta)
    {
        if (_hintLeft > 0 && (_hintLeft -= delta) <= 0) _hint.Text = "";
    }
}
