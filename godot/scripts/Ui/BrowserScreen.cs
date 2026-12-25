using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using static DrainSimMapEditor.Ui.Widgets;

namespace DrainSimMapEditor.Ui;

/// <summary>Level browser ("Edit level"): one card per project, with open, duplicate, rename and delete; search, sorting and
/// folders above them (playtest 2, 58).</summary>
public partial class BrowserScreen : Control
{
    readonly App _app;
    HFlowContainer _grid;

    public BrowserScreen(App app)
    {
        _app = app;
        Fill(this);
        AddChild(Backdrop(2));

        var margin = Fill(Margins(96, 48, 96, 32));
        AddChild(margin);
        var col = VBox(16);
        margin.AddChild(col);

        var back = Btn("‹  Back", app.ShowStart, "FlatButton");
        back.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        col.AddChild(back);
        var head = HBox(12);
        head.AddChild(Lbl("Your levels", "HeaderLarge"));
        head.AddChild(Spacer());
        var openFolder = Btn("Open project folder", OpenProjectsFolder, "FlatButton");
        openFolder.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        head.AddChild(openFolder);
        col.AddChild(head);

        _tools = HBox(12);
        _search = new LineEdit { PlaceholderText = "Search levels", ClearButtonEnabled = true, CustomMinimumSize = new Vector2(320, 0) }; EscFrom(_search, OnEsc);
        _search.TextChanged += _ => Arrange();
        _tools.AddChild(_search);
        _sort = new OptionButton { TooltipText = "The order of the levels", FocusMode = FocusModeEnum.None };
        foreach (var s in Sorts) _sort.AddItem(s);
        _sort.Selected = Math.Clamp(app.Settings.LevelSort, 0, Sorts.Length - 1);
        _sort.ItemSelected += i => { app.Settings.LevelSort = (int)i; if (app.Settings.ProjectsDirRunOverride == null) app.Settings.Save(); Arrange(); };
        _tools.AddChild(_sort);
        _folders = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _folders.AddThemeConstantOverride("h_separation", 8);
        _tools.AddChild(_folders);
        col.AddChild(_tools);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        col.AddChild(scroll);
        _grid = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _grid.AddThemeConstantOverride("h_separation", 18);
        _grid.AddThemeConstantOverride("v_separation", 18);
        scroll.AddChild(_grid);
        Refresh();
    }

    public static readonly string[] Sorts = { "Last edited first", "Name A to Z", "Newest first" };
    HBoxContainer _tools;
    LineEdit _search;
    OptionButton _sort;
    HFlowContainer _folders;
    Label _none;
    Button _dropFolder;
    string _folder;   // the folder shown; null = all levels
    readonly List<(LevelProject P, Control Card)> _cards = new();

    /// <summary>"Level 2" before "Level 10".</summary>
    static string NameKey(string t) => Regex.Replace(t ?? "", @"\d+", m => m.Value.PadLeft(12, '0'));

    static bool Fits(LevelProject p, string query)
    {
        string text = $"{p.Title} {p.Name} {p.ListFolder} {p.Description} {BaseWorlds.Get(p.BaseWorld).Name}";
        return query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Show the cards that fit the folder and the search, in the chosen order. While searching, all folders count.</summary>
    void Arrange()
    {
        string q = _search.Text.Trim();
        var order = _sort.Selected switch
        {
            1 => _cards.OrderBy(c => NameKey(c.P.Title), StringComparer.CurrentCultureIgnoreCase),
            2 => _cards.OrderByDescending(c => c.P.Created),
            _ => _cards.OrderByDescending(c => c.P.Modified),
        };
        int at = 0, shown = 0;
        foreach (var (p, card) in order.ToList())
        {
            card.Visible = q.Length > 0 ? Fits(p, q) : _folder == null || p.ListFolder == _folder;
            if (card.Visible) shown++;
            _grid.MoveChild(card, at++);
        }
        if (_none != null)
        {
            bool empty = q.Length == 0 && _folder != null;   // a folder made with "+" and nothing in it yet
            _none.Visible = shown == 0; _none.Text = empty ? "This folder is empty. To fill it: click All levels, then ••• on a level, then Move to folder." : "No level fits.";
            _dropFolder.Visible = shown == 0 && empty;
        }
        foreach (var b in _folders.GetChildren().OfType<Button>().Where(b => b.HasMeta("folder"))) b.SetPressedNoSignal(q.Length == 0 && b.GetMeta("folder").AsString() == (_folder ?? "*"));
    }

    /// <summary>The titles of the cards shown, in their order (tests).</summary>
    public IEnumerable<string> ShownTitles() => _cards.Where(c => c.Card.Visible).OrderBy(c => c.Card.GetIndex()).Select(c => c.P.Title);

    IEnumerable<string> FolderNames() => _cards.Select(c => c.P.ListFolder).Where(f => f.Length > 0).Concat(LevelProject.ListFolders(_app.Settings.EffectiveProjectsDir)).Distinct().OrderBy(NameKey, StringComparer.CurrentCultureIgnoreCase);

    void FillFolders()
    {
        foreach (var c in _folders.GetChildren()) { _folders.RemoveChild(c); c.QueueFree(); }
        var names = FolderNames().ToList();
        if (_folder != null && !names.Contains(_folder)) _folder = null;
        if (names.Count == 0)
        {
            _folders.AddChild(Btn("+  New folder", NewFolder));
            return;
        }
        void Chip(string text, string folder, int n)
        {
            var b = new Button { Text = $"{text}  ({n})", ToggleMode = true, FocusMode = FocusModeEnum.None };
            b.SetMeta("folder", folder ?? "*");
            b.Pressed += () => { _folder = folder; _search.Text = ""; Arrange(); };
            if (folder != null)
            {
                b.TooltipText = "Right click: rename or remove this folder";
                b.GuiInput += e => { if (e is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }) FolderMenu(b, folder, n); };
            }
            _folders.AddChild(b);
        }
        Chip("All levels", null, _cards.Count);
        foreach (var f in names) Chip(f, f, _cards.Count(c => c.P.ListFolder == f));
        var plus = Btn("+", NewFolder); plus.TooltipText = "New folder"; plus.FocusMode = FocusModeEnum.None; plus.CustomMinimumSize = new Vector2(40, 0);
        _folders.AddChild(plus);
    }

    /// <summary>"+" beside the folders (playtest 3): a name, and the levels that go into it.</summary>
    void NewFolder()
    {
        var d = new ConfirmationDialog { Title = "New folder", OkButtonText = "Create", MinSize = new Vector2I(460, 0), Theme = UiTheme.Shared };
        var box = VBox(8);
        var edit = new LineEdit { PlaceholderText = "Name", MaxLength = 40, CustomMinimumSize = new Vector2(420, 0) };
        box.AddChild(Lbl("Name of the folder"));
        box.AddChild(edit);
        box.AddChild(Gap(4));
        box.AddChild(Lbl("Move levels into it"));
        var how = Lbl("Tick the levels that should go into the new folder. None is fine too: you can move levels later.", "Muted", wrap: true);
        how.CustomMinimumSize = new Vector2(420, 0); box.AddChild(how);   // (without a width a wrapped text asks for one word per line: a dialog taller than the screen)
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(420, Math.Min(260, 36 * _cards.Count + 4)), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var list = VBox(2); list.SizeFlagsHorizontal = SizeFlags.ExpandFill; scroll.AddChild(list); box.AddChild(scroll);
        var picks = _cards.OrderBy(c => NameKey(c.P.Title), StringComparer.CurrentCultureIgnoreCase)
            .Select(c => (c.P, Box: new CheckBox { Text = c.P.Title + (c.P.ListFolder.Length > 0 ? $"   (now in {c.P.ListFolder})" : ""), FocusMode = FocusModeEnum.None })).ToList();
        void Say() { int n = picks.Count(p => p.Box.ButtonPressed); d.OkButtonText = n == 0 ? "Create empty folder" : n == 1 ? "Create and move 1 level" : $"Create and move {n} levels"; }
        foreach (var (_, b) in picks) { list.AddChild(b); b.Toggled += _ => Say(); }
        Say();
        d.AddChild(box); d.RegisterTextEnter(edit);
        d.GetOkButton().Disabled = true; edit.TextChanged += t => d.GetOkButton().Disabled = t.Trim().Length == 0;
        d.Confirmed += () =>
        {
            string name = edit.Text.Trim(); var into = picks.Where(p => p.Box.ButtonPressed).Select(p => p.P).ToList();
            d.QueueFree();
            if (name.Length == 0) return;
            try
            {
                string dir = _app.Settings.EffectiveProjectsDir;
                LevelProject.SaveListFolders(dir, LevelProject.ListFolders(dir).Append(name));
                foreach (var p in into) p.MoveToListFolder(name);
                _folder = name; _search.Text = ""; Refresh();
            }
            catch (Exception e) { Info(this, "New folder", e.Message); }
        };
        d.Canceled += () => d.QueueFree();
        AddChild(d); d.PopupCentered(); edit.GrabFocus();
    }

    /// <summary>Right click on a folder (UX round 5, D).</summary>
    void FolderMenu(Button at, string folder, int levels)
    {
        var pop = new PopupMenu();
        pop.AddItem("Rename ...", 0); pop.AddItem(levels == 0 ? "Remove" : "Remove (the levels stay)", 1);
        pop.IdPressed += id =>
        {
            if (id == 0) Prompt(this, "Rename folder", "New name:", folder, "Rename", t => RenameFolder(folder, t), 40);
            else if (levels == 0) DropFolder(folder);
            else Confirm(this, "Remove folder", $"Remove the folder \"{folder}\"? Its {(levels == 1 ? "level stays" : $"{levels} levels stay")}, without a folder.", "Remove folder", () => DropFolder(folder));
        };
        pop.PopupHide += () => pop.QueueFree();
        AddChild(pop);
        pop.Position = (Vector2I)(at.GetScreenPosition() + new Vector2(0, at.GetScreenTransform().Y.Y * at.Size.Y + 4)); pop.Popup();   // under the folder
    }

    /// <summary>The levels of a folder into another one ("" = none); a name that is there already joins the two.</summary>
    void RenameFolder(string from, string to)
    {
        to = (to ?? "").Trim();
        if (to.Length == 0 || to == from) return;
        MoveAll(from, to, "Rename folder"); if (_folder == from) _folder = to;
        Refresh();
    }
    void DropFolder(string folder)
    {
        MoveAll(folder, "", "Remove folder"); if (_folder == folder) _folder = null;
        Refresh();
    }
    void MoveAll(string from, string to, string what)
    {
        string dir = _app.Settings.EffectiveProjectsDir;
        try
        {
            foreach (var (p, _) in _cards.Where(c => c.P.ListFolder == from)) p.MoveToListFolder(to);
            LevelProject.SaveListFolders(dir, LevelProject.ListFolders(dir).Where(f => f != from).Concat(to.Length > 0 ? new[] { to } : Array.Empty<string>()));
        }
        catch (Exception e) { Info(this, what, e.Message); }
    }

    /// <summary>Esc = one page back, as on every page (UX round 5, E). Windows over the list take Esc first.</summary>
    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape }) { GetViewport().SetInputAsHandled(); OnEsc(); }
    }
    void OnEsc()
    {
        if (_search.Text.Length > 0) { _search.Text = ""; Arrange(); return; }   // first the search, then the page
        _app.ShowStart();
    }

    void MoveToFolder(LevelProject p)
    {
        var d = new ConfirmationDialog { Title = "Move to folder", OkButtonText = "Move to new folder", MinSize = new Vector2I(460, 0), Theme = UiTheme.Shared };
        var box = VBox(8);
        void Put(string name)
        {
            d.QueueFree();
            try { p.MoveToListFolder(name); Refresh(); }
            catch (Exception e) { Info(this, "Move to folder", e.Message); }
        }
        var title = Lbl($"Put \"{p.Title}\" into:", wrap: true); title.CustomMinimumSize = new Vector2(420, 0); box.AddChild(title);
        foreach (var f in FolderNames().Where(f => f != p.ListFolder)) { var b = Btn(f, () => Put(f)); b.Alignment = HorizontalAlignment.Left; box.AddChild(b); }
        if (p.ListFolder.Length > 0) { var b = Btn("No folder", () => Put("")); b.Alignment = HorizontalAlignment.Left; box.AddChild(b); }
        box.AddChild(Lbl("New folder:"));
        var edit = new LineEdit { PlaceholderText = "Name", MaxLength = 40 };
        box.AddChild(edit);
        box.AddChild(Lbl("Only sorts this list; the files stay where they are.", "Muted"));
        d.AddChild(box);
        d.RegisterTextEnter(edit);
        d.GetOkButton().Disabled = true; edit.TextChanged += t => d.GetOkButton().Disabled = t.Trim().Length == 0;   // (the folders above move at once)
        d.Confirmed += () => { if (edit.Text.Trim().Length > 0) Put(edit.Text); };
        d.Canceled += () => d.QueueFree();
        AddChild(d);
        d.PopupCentered();
        edit.GrabFocus();
    }

    void Refresh()
    {
        _cards.Clear();
        foreach (var c in _grid.GetChildren()) c.QueueFree();
        var broken = new System.Collections.Generic.List<(string, string)>();
        var projects = LevelProject.List(_app.Settings.EffectiveProjectsDir, broken);
        _tools.Visible = projects.Count > 0;
        if (projects.Count == 0 && broken.Count == 0)
        {
            var empty = VBox(12);
            empty.AddChild(Gap(60));
            empty.AddChild(Lbl("No levels yet.", "HeaderMedium"));
            empty.AddChild(Lbl($"Levels are kept in {_app.Settings.EffectiveProjectsDir}", "Muted"));
            var create = Btn("Create level", _app.ShowCreate, "AccentButton", 200);
            create.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            empty.AddChild(create);
            _grid.AddChild(empty);
            return;
        }
        foreach (var c in _grid.GetChildren()) _grid.RemoveChild(c);   // (the old ones are only queued: they would count as places in the order)
        foreach (var p in projects) { var card = Card(p); _grid.AddChild(card); _cards.Add((p, card)); }
        foreach (var (folder, reason) in broken) _grid.AddChild(BrokenCard(folder, reason));
        _none = Lbl("No level fits.", "Muted");
        _grid.AddChild(_none);
        _dropFolder = Btn("Remove this folder", () => DropFolder(_folder), "FlatButton"); _grid.AddChild(_dropFolder);
        FillFolders();
        Arrange();
    }

    /// <summary>A level whose file cannot be read (it was left out of the list without a word): why, and its earlier versions.</summary>
    Control BrokenCard(string folder, string reason)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", CustomMinimumSize = new Vector2(320, 0) };
        var box = VBox(8);
        card.AddChild(box);
        string name = Path.GetFileName(folder);
        var title = Lbl(name); title.AddThemeFontSizeOverride("font_size", 20); box.AddChild(title);
        var why = Lbl("This level cannot be read.", wrap: true); why.AddThemeColorOverride("font_color", UiTheme.Error); why.CustomMinimumSize = new Vector2(296, 0); box.AddChild(why);
        var more = Lbl(reason.Length > 160 ? reason[..160] + " ..." : reason, "Muted", wrap: true); more.CustomMinimumSize = new Vector2(296, 0); box.AddChild(more);
        box.AddChild(Btn("Earlier versions ...", () => ShowVersions(folder, name)));
        box.AddChild(Btn("Show in file manager", () => OS.ShellShowInFileManager(folder), "FlatButton"));
        return card;
    }

    void ShowVersions(string folder, string title) => AddChild(new VersionsPanel(folder, title, v =>
    {
        try { _app.ReopenEditor(LevelProject.Load(folder, v.Current ? null : v.Path), v); }
        catch (Exception e) { Info(this, "Load a version", $"It could not be loaded:\n{e.Message}"); }
    }));

    Control Card(LevelProject p)
    {
        var card = new PanelContainer { ThemeTypeVariation = "Card", CustomMinimumSize = new Vector2(320, 0), MouseFilter = MouseFilterEnum.Stop };
        static Label Line(string text)
        {
            var l = Lbl(text, "Muted");
            l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            l.TooltipText = text;
            l.MouseFilter = MouseFilterEnum.Pass;
            return l;
        }
        var box = VBox(6);
        card.AddChild(box);
        var tex = LoadImage(p.CardImagePath) ?? LoadImage(BaseWorlds.PreviewPath(p.BaseWorld));
        box.AddChild(Picture(tex, new Vector2(300, 169)));
        var title = Lbl(p.Title);
        title.AddThemeFontSizeOverride("font_size", 20);
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        title.TooltipText = p.Title; title.MouseFilter = MouseFilterEnum.Pass;
        title.CustomMinimumSize = new Vector2(300, 0);   // a line of its own: beside the buttons it was cut after 16 letters (UX round 6)
        box.AddChild(title);
        var row = HBox(4);
        var rename = Btn("Rename", () => OnMenu(p, 2), "FlatButton");   // 4.3: renaming was hidden in the ••• menu
        rename.TooltipText = "Rename (the folder and scene name follow the title)";
        rename.FocusMode = FocusModeEnum.None;
        row.AddChild(rename);
        row.AddChild(Spacer());
        var menu = new MenuButton { Text = "•••", Flat = true, TooltipText = "More" };
        var pop = menu.GetPopup();
        pop.AddItem("Open", 0);
        pop.AddItem("Earlier versions ...", 5);
        pop.AddItem("Duplicate", 1);
        pop.AddItem("Rename", 2);
        pop.AddItem("Move to folder ...", 6);
        pop.AddItem("Show in file manager", 3);
        pop.AddSeparator();
        pop.AddItem("Delete", 4);
        pop.IdPressed += id => OnMenu(p, (int)id);
        var del = Btn("Delete", () => OnMenu(p, 4), "FlatButton");
        del.TooltipText = "Move this level to the trash (asks first)";
        del.AddThemeColorOverride("font_color", UiTheme.Error);
        del.AddThemeColorOverride("font_hover_color", UiTheme.Error.Lightened(0.3f));
        del.FocusMode = FocusModeEnum.None;
        row.AddChild(del);
        row.AddChild(menu);
        box.AddChild(row);
        box.AddChild(Line($"{BaseWorlds.Get(p.BaseWorld).Name}   ·   edited {LevelProject.Ago(p.Modified)}"));
        // playtest 2, 53: DrainSim keeps what was exported last; only its own editor can update a level on the Workshop
        bool older = p.LastExported is DateTime ex && p.Modified > ex.AddMinutes(1);
        var state = Line(p.LastExported.HasValue ? $"exported {LevelProject.Ago(p.LastExported.Value)}{(older ? ", saved since" : "")}" : "not exported yet");
        if (older) state.TooltipText += "\n\nDrainSim still has the version you exported. To update it: open the level, Esc > Publish,\nthen upload it again from DrainSim's level editor (only that can update a Workshop level).";
        box.AddChild(state);
        box.AddChild(Line((p.ListFolder.Length > 0 ? $"{p.ListFolder}   ·   " : "") + $"projects/{p.Name}"));   // (a line of its own: folder and export state were cut off)
        card.MouseEntered += () => card.ThemeTypeVariation = "CardHover";
        card.MouseExited += () => card.ThemeTypeVariation = "Card";
        card.GuiInput += e =>
        {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) Open(p);
        };
        return card;
    }

    void Open(LevelProject p)
    {
        try { _app.OpenEditor(LevelProject.Load(p.Folder)); }
        catch (Exception e) { Info(this, "Open level", $"Could not open {p.Name}:\n{e.Message}"); }
    }

    void OnMenu(LevelProject p, int id)
    {
        switch (id)
        {
            case 0: Open(p); break;
            case 6: MoveToFolder(p); break;
            case 5: ShowVersions(p.Folder, p.Title); break;
            case 1:
                Prompt(this, "Duplicate level", "Title of the copy:", p.Title + " copy", "Duplicate", t =>
                {
                    try { p.Duplicate(t); Refresh(); }
                    catch (Exception e) { Info(this, "Duplicate", e.Message); }
                }, LevelProject.TitleMax);
                break;
            case 2:
                Prompt(this, "Rename level", "New title (the folder and scene name follow it):", p.Title, "Rename", t =>
                {
                    try { p.Rename(t); Refresh(); }
                    catch (Exception e) { Info(this, "Rename", e.Message); }
                }, LevelProject.TitleMax);
                break;
            case 3: OS.ShellShowInFileManager(p.Folder); break;
            case 4:
                Confirm(this, "Delete level", $"Move \"{p.Title}\" (projects/{p.Name}) to the trash?\n\nScenes already exported to the level editor stay there.", "Move to trash", () =>
                {
                    var err = OS.MoveToTrash(p.Folder);
                    if (err != Error.Ok) Info(this, "Delete", $"Could not move it to the trash ({err}).");
                    Refresh();
                });
                break;
        }
    }

    void OpenProjectsFolder()
    {
        string dir = _app.Settings.EffectiveProjectsDir;
        Directory.CreateDirectory(dir);
        OS.ShellOpen(dir);
    }
}
