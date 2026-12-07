using Godot;

namespace Riverborn.UI;

/// <summary>Minimal HUD (brief §8): objective, stamina, rhythm pips, speed, a hint line, and the controls.</summary>
public partial class Hud : CanvasLayer
{
    private Label _objective = null!, _status = null!, _hint = null!, _help = null!;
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

        _hint = MakeLabel(19);
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _hint.Position = new Vector2(-500, -110);
        _hint.Size = new Vector2(1000, 40);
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

    public void SetObjective(string text) => _objective.Text = text;
    public void SetStatus(string text) => _status.Text = text;
    public void ToggleHelp() => _help.Visible = !_help.Visible;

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
