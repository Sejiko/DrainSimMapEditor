using System.Collections.Generic;
using System.Linq;
using DrainSimMapEditor.Objects;
using Godot;

namespace DrainSimMapEditor.Ui;

/// <summary>Bottom-centre hotbar: nine prefab slots (keys 1-9).</summary>
public partial class Hotbar : HBoxContainer
{
    readonly HotbarSlot[] _slots = new HotbarSlot[9];
    public string[] Ids = new string[9];
    /// <summary>Each slot's own material ("": the piece's normal one); choosing another in Tab does not change it (playtest 1).</summary>
    public string[] Mats = System.Linq.Enumerable.Repeat("", 9).ToArray();
    public int Active = -1;

    public Hotbar()
    {
        AddThemeConstantOverride("separation", 6);
        MouseFilter = MouseFilterEnum.Ignore;
        for (int i = 0; i < 9; i++) { _slots[i] = new HotbarSlot { Number = i + 1 }; AddChild(_slots[i]); }
    }

    public void Refresh()
    {
        for (int i = 0; i < 9; i++)
        {
            _slots[i].Prefab = Prefabs.Get(Ids[i] ?? ""); _slots[i].Mat = Mats[i] ?? "";
            _slots[i].Active = i == Active;
            _slots[i].QueueRedraw();
        }
    }
}

public partial class HotbarSlot : Control
{
    public int Number;
    public Prefab Prefab;
    public string Mat = "";
    public bool Active;
    public HotbarSlot() { CustomMinimumSize = new Vector2(76, 88); MouseFilter = MouseFilterEnum.Ignore; }

    public override void _Draw()
    {
        var r = new Rect2(Vector2.Zero, Size);
        DrawStyleBox(UiTheme.Box(UiTheme.Background with { A = 0.85f }, Active ? UiTheme.Accent : UiTheme.Border, 9, Active ? 3 : 1), r);
        PrefabIcon.DrawPrefab(this, new Rect2(9, 6, Size.X - 18, Size.X - 22), Prefab, Mat);
        var font = ThemeDB.FallbackFont;
        var slot = Act.Slot1 + (Number - 1);
        DrawString(font, new Vector2(6, 16), Keys.Changed(slot) ? Keys.Name(slot, true) : Number.ToString(), HorizontalAlignment.Left, Size.X - 10, 14, Active ? UiTheme.Hover : UiTheme.Muted);
        string name = ShortName(font, Prefab, Size.X - 8);
        var sz = font.GetStringSize(name, HorizontalAlignment.Left, -1, 13);
        DrawString(font, new Vector2((Size.X - sz.X) / 2, Size.Y - 7), name, HorizontalAlignment.Left, -1, 13, Active ? UiTheme.Text : UiTheme.Muted);
    }

    static readonly Dictionary<string, string> Shorts = new()
    {
        ["cone"] = "Cone", ["wall_door"] = "Door wall", ["wall_window"] = "Window", ["road_closed"] = "Sign", ["standing_water"] = "Water", ["player_start"] = "Player", ["truck_spawn"] = "Truck",
        ["drainsim_street_light"] = "Street light", ["construction_light"] = "Mast light", ["inflatable_barrier"] = "Barrier",
        ["water_vacuum"] = "Vacuum", ["water_source"] = "Source", ["clogged_drain"] = "Clogged", ["broken_pipe"] = "Leak", ["flood_inflow"] = "Inflow",
    };

    /// <summary>The prefab's name when it fits the slot, else a known short name, else its first word.</summary>
    public static string ShortName(Font font, Prefab p, float width)
    {
        if (p == null) return "";
        bool Fits(string t) => font.GetStringSize(t, HorizontalAlignment.Left, -1, 13).X <= width;
        if (Shorts.TryGetValue(p.Id, out var pick) && p.Id == "water_source") return pick;   // two "Water ..." slots side by side
        if (Fits(p.Name)) return p.Name;
        if (Shorts.TryGetValue(p.Id, out var s) && Fits(s)) return s;
        return p.Name.Split(' ', ',')[0];
    }
}
