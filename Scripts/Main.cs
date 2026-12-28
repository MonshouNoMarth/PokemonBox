using System.Text;
using Godot;

namespace PokemonBox;

/// <summary>Whole UI, built in code: save boxes on the left, Pokémon details in the middle, the SQLite Box on the right.</summary>
public partial class Main : Control
{
    private const int Slots = BoxDatabase.PageSize, SaveSlots = 30, SlotSize = 56, SlotGap = 2;
    // Palette: neutral dark surfaces, one accent. Every control takes its look from BuildTheme().
    private static readonly Color Bg = new("0e1117"), Surface = new("161b24"), Raised = new("1f2632"), Line = new("2b3444"),
        Ink = new("e7ebf3"), Muted = new("8a94a8"), Accent = new("5b8cff");

    // The Box lives in <user home>/PokemonBox so other projects can find it easily.
    private static readonly string BoxDir = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "PokemonBox");
    private readonly BoxDatabase _db = new(Path.Combine(BoxDir, "pokemonbox.sqlite"));
    private readonly Dictionary<(int Box, int Slot), Mon> _selected = [];
    private readonly Dictionary<string, Texture2D> _sprites = [];
    private readonly Button[] _saveSlots = new Button[SaveSlots], _boxSlots = new Button[Slots];
    private Mon?[] _saveMons = [], _boxMons = [];
    private Action _onConfirm = static () => { };
    private List<Mon> _targets = []; // what the Box menu acts on: one Pokémon or the multi-selection
    private List<Mon> _held = [];    // Box Pokémon picked up with "Mover", waiting for a destination slot
    private readonly Dictionary<long, Mon> _boxSelected = [];
    private Task _markWrites = Task.CompletedTask;
    private SaveService? _save;
    private int _saveBox, _boxPage;
    private bool _busy, _refreshQueued, _realBoxes = true;
    private string _boxTitle = "";
    private List<(long Id, string Label)> _saves = [];

    private GridContainer _saveGrid = null!;
    private Label _saveTitle = null!, _saveBoxName = null!, _boxName = null!, _boxTotal = null!, _infoName = null!, _infoText = null!, _status = null!;
    private TextureRect _infoSprite = null!;
    private Button _depositSelected = null!, _depositBox = null!, _depositAll = null!;
    private FileDialog _fileDialog = null!;
    private ConfirmationDialog _confirm = null!, _rename = null!;
    private LineEdit _renameEdit = null!;
    private LineEdit _search = null!;
    private OptionButton _gameFilter = null!, _sort = null!, _legality = null!;
    private Button _shinyOnly = null!, _markedOnly = null!;
    private PopupMenu _menu = null!, _marksMenu = null!;
    private AcceptDialog _details = null!;
    private RichTextLabel _detailsText = null!;
    private TextureRect _detailsSprite = null!;
    private Button _selectToggle = null!, _selectActions = null!;
    private AcceptDialog _stats = null!;
    private RichTextLabel _statsText = null!;
    private ConfirmationDialog _order = null!;
    private OptionButton _orderBy = null!, _language = null!;
    private Button _sound = null!, _packages = null!; // _sound is a toggle chip: pressed = on
    private Control _overlay = null!;
    private Effects _fx = null!;

    public override async void _Ready()
    {
        BuildUi();
        ShowSave();
        GetWindow().FilesDropped += files => { if (files is [var file, ..]) OpenSave(file); };
        var (language, sound) = ("es", true);
        string welcome = _status.Text;
        _status.Text = "Preparando el Box… (si viene de una versión anterior, se actualiza ahora)";
        if (await Run(() =>
            {
                // Private to this user where the OS supports it: the Box holds trainer names and file paths.
                if (OperatingSystem.IsWindows()) Directory.CreateDirectory(BoxDir);
                else Directory.CreateDirectory(BoxDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                var legacy = ProjectSettings.GlobalizePath("user://pokemonbox.sqlite"); // v0.1 location: move it once
                if (File.Exists(legacy) && !File.Exists(_db.Path)) File.Move(legacy, _db.Path);
                _db.Init();
                (language, sound) = (_db.Setting("language", "es"), _db.Setting("sound", "1") == "1");
                SaveService.Language = language;
            }, "No se pudo abrir la base de datos"))
        {
            _language.Select(Math.Max(0, Array.IndexOf(SaveService.Languages, language)));
            _sound.SetPressedNoSignal(sound);
            _fx.Muted = !sound;
            _status.Text = welcome;
            await RefreshBox();
        }
        if (OS.GetCmdlineUserArgs() is [var path, ..]) OpenSave(path); // godot -- <save path>
        _packages.Visible = PackageUpdater.Available; // running from the project, not an exported build
        if (_packages.Visible)
            try { if (await PackageUpdater.CheckAsync() is { Count: > 0 and var n }) _packages.Text = $"Actualizar paquetes ({n})"; }
            catch (Exception) { /* offline: the button still checks on demand */ }
    }

    // ---------------------------------------------------------------- actions

    /// <summary>Runs blocking work (PKHeX / SQLite / disk) off the main thread; the UI stays locked meanwhile.</summary>
    private async Task<bool> Run(Action work, string error)
    {
        if (_busy) return false;
        SetBusy(true);
        try { await Task.Run(work); return true; }
        catch (Exception e)
        {
            _status.Text = $"{error}: {e.Message}";
            _fx.Play(Effects.Sfx.Error);
            return false;
        }
        finally { SetBusy(false); }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateButtons();
        if (!busy && _refreshQueued) _ = RefreshBox(); // a filter changed while we were working
    }

    private async void OpenSave(string path)
    {
        SaveService? loaded = null;
        Mon?[] mons = [];
        if (!await Run(() => { loaded = SaveService.Load(path); mons = loaded.ReadBox(0); }, "No se pudo abrir la partida")) return;
        (_save, _saveBox, _saveMons) = (loaded, 0, mons);
        _selected.Clear();
        _status.Text = $"Partida abierta: {path}";
        ShowSave();
    }

    private async void MoveSaveBox(int delta)
    {
        if (_save is not { } save || _busy) return;
        int pages = save.BoxCount + 1; // the party comes first, as page -1
        int box = (_saveBox + 1 + delta + pages) % pages - 1;
        Mon?[] mons = [];
        if (!await Run(() => mons = save.ReadBox(box), "No se pudo leer la caja")) return;
        (_saveBox, _saveMons) = (box, mons);
        ShowSave();
        Turn(_saveGrid);
    }

    private async void MoveBoxPage(int delta)
    {
        _boxPage += delta;
        await RefreshBox();
        Turn(_boxSlots[0].GetParent<Control>());
    }

    private void Turn(Control grid)
    {
        Effects.FadeIn(grid);
        _fx.Play(Effects.Sfx.Page);
    }

    private void FilterChanged()
    {
        _boxPage = 0;
        _ = RefreshBox();
    }

    /// <summary>
    /// Without filters the Box shows its real boxes (fixed slots, movable Pokémon);
    /// with a filter or a sort order it shows the matching Pokémon as a paged result list.
    /// </summary>
    private async Task RefreshBox(int? goToPos = null)
    {
        if (_busy) { _refreshQueued = true; return; }
        _refreshQueued = false;
        var filter = new BoxFilter(_search.Text.Trim(), _gameFilter.Selected > 0 ? _gameFilter.GetSelectedId() : 0, _shinyOnly.ButtonPressed, _sort.Selected, _markedOnly.ButtonPressed, _legality.Selected);
        bool real = filter == BoxFilter.None;
        int count = 0, total = 0, pages = 1, page = _boxPage;
        string name = "Resultados";
        Mon?[] mons = [];
        var saves = _saves;
        if (!await Run(() =>
            {
                (total, saves) = (_db.Count(), _db.Saves());
                count = real ? total : _db.Count(filter);
                pages = real ? _db.BoxCount() : Math.Max(1, (count + Slots - 1) / Slots);
                page = real && goToPos is { } pos ? Math.Min(pos / Slots, pages - 1) : ((page % pages) + pages) % pages;
                if (real) (name, mons) = _db.Box(page);
                else mons = _db.Page(page, filter);
            }, "No se pudo leer el Box")) return;
        (_realBoxes, _boxTitle) = (real, name);
        (_boxPage, _boxMons) = (page, mons);
        _boxName.Text = $"{name}  ({page + 1}/{pages})";
        _boxTotal.Text = count == total ? $"{total} Pokémon en el Box" : $"{count} de {total} Pokémon";
        FillSlots(_boxSlots, mons, false);
        if (!saves.SequenceEqual(_saves)) // new save deposited: rebuild the game filter, keeping the selection
        {
            long selected = filter.SaveId;
            _saves = saves;
            _gameFilter.Clear();
            _gameFilter.AddItem("Todas las partidas", 0);
            foreach (var (id, label) in saves) _gameFilter.AddItem(label, (int)id);
            _gameFilter.Select(Math.Max(0, _gameFilter.GetItemIndex((int)selected)));
        }
    }

    private async void AskDeposit(int scope) // 0 = selection, 1 = current box, 2 = whole save
    {
        if (_save is not { } save) return;
        List<Mon> mons = scope switch { 0 => [.. _selected.Values], 1 => [.. _saveMons.OfType<Mon>()], _ => [] };
        if (scope == 2 && !await Run(() => mons = save.ReadAll(), "No se pudo leer la partida")) return; // every PC box; the party is never swept in
        mons = save.Depositable(mons);
        if (mons.Count == 0) { _status.Text = "No hay Pokémon que depositar (el primer miembro del equipo nunca sale)."; return; }
        Confirm("Depositar en el Box", "Depositar", () => Deposit(save, mons), $"Vas a depositar {mons.Count} Pokémon en el Box.\n\nSe quitarán de la partida y la partida se guardará:\nno se pueden devolver.\nDe los clones exactos solo se guarda un ejemplar.\n\nAntes se crea una copia (.bak) junto al archivo.");
    }

    /// <summary>Optional: looks for newer stable NuGet packages and, if the user agrees, writes them to the .csproj.</summary>
    private async void UpdatePackages()
    {
        List<PackageUpdater.Update> updates = [];
        _status.Text = "Buscando versiones estables nuevas en NuGet…";
        if (!await Run(() => updates = PackageUpdater.CheckAsync().GetAwaiter().GetResult(), "No se pudo consultar NuGet")) return;
        _packages.Text = updates.Count == 0 ? "Actualizar paquetes" : $"Actualizar paquetes ({updates.Count})";
        _status.Text = updates.Count == 0 ? "Los paquetes NuGet ya están en su última versión estable." : $"Hay {updates.Count} paquete(s) NuGet con una versión estable nueva.";
        if (updates.Count == 0) return;
        Confirm("Actualizar paquetes NuGet", "Actualizar", async () =>
        {
            string? failure = null;
            _status.Text = "Actualizando y comprobando que el proyecto compila…";
            if (!await Run(() => failure = PackageUpdater.Apply(updates), "No se pudieron actualizar los paquetes")) return;
            if (failure is null) _packages.Text = "Actualizar paquetes";
            else _fx.Play(Effects.Sfx.Error);
            _status.Text = failure is null
                ? "Paquetes actualizados. Cierra la aplicación, pulsa Compilar en Godot y vuelve a ejecutarla."
                : $"No se ha cambiado nada: el proyecto no compila con las versiones nuevas. {failure}";
        }, string.Join("\n", updates.Select(u => $"{u.Id}: {u.Current} → {u.Latest}")) + "\n\nSe cambian las versiones en PokemonBox.csproj (queda una copia .bak)\ny se comprueba que el proyecto compila; si no, se deja como estaba.\nLos paquetes nuevos se usan tras volver a compilar en Godot.");
    }

    private void Confirm(string title, string ok, Action action, string text)
    {
        (_confirm.Title, _confirm.OkButtonText, _confirm.DialogText, _onConfirm) = (title, ok, text, action);
        _confirm.PopupCentered();
    }

    /// <summary>A file dropped on the window while a confirmation is open replaces the save; the old confirmation must not act on the new one.</summary>
    private bool IsStillOpen(SaveService save)
    {
        if (_save == save) return true;
        _status.Text = "La partida abierta ha cambiado; no se ha hecho nada. Repite la operación.";
        _fx.Play(Effects.Sfx.Error);
        return false;
    }

    private async void Deposit(SaveService save, List<Mon> mons)
    {
        if (!IsStillOpen(save)) return;
        int box = _saveBox;
        (int Added, int Clones, int FirstPos) result = default;
        SaveService? reloaded = null;
        Mon?[] boxMons = [];
        bool ok = await Run(() =>
        {
            try { result = _db.Deposit(save, mons, _realBoxes ? _boxPage * Slots : 0); }
            finally { (reloaded, boxMons) = Reload(save, box); } // memory always mirrors the file
        }, "No se pudo depositar");
        if (reloaded is not null) (_save, _saveMons) = (reloaded, boxMons);
        _selected.Clear();
        ShowSave();
        if (!ok) return;
        FlyBetween(mons, _saveSlots, box, _boxSlots);
        _fx.Play(Effects.Sfx.Deposit);
        _status.Text = $"Depositados: {result.Added}." + (result.Clones > 0 ? $" {result.Clones} clones exactos ya estaban en el Box y se han quitado de la partida." : "");
        await RefreshBox(result.FirstPos);
    }

    /// <summary>Reads the save again after an operation. If that fails the old view stays, which is safe: writes are refused once the file differs from it.</summary>
    private static (SaveService?, Mon?[]) Reload(SaveService save, int box)
    {
        try { var fresh = SaveService.Load(save.Path); return (fresh, fresh.ReadBox(box)); }
        catch (Exception e) { GD.PrintErr($"Reload: {e.Message}"); return (null, []); } // never masks the error of the operation itself
    }

    /// <summary>The way back: Box Pokémon go into the open Gen 7 save, from the box being viewed onwards, and leave the Box.</summary>
    private async void Withdraw(SaveService save, List<Mon> mons)
    {
        if (!IsStillOpen(save)) return;
        int box = _saveBox;
        (int Moved, int Rejected) result = default;
        SaveService? reloaded = null;
        Mon?[] boxMons = [];
        bool ok = await Run(() =>
        {
            try { _markWrites.Wait(); result = _db.Withdraw(save, mons, box); }
            finally { (reloaded, boxMons) = Reload(save, box); }
        }, "No se pudo retirar");
        if (reloaded is not null) (_save, _saveMons) = (reloaded, boxMons);
        foreach (var m in mons) _boxSelected.Remove(m.Id);
        ShowSave();
        if (!ok) return;
        FlyBetween(mons, _boxSlots, _boxPage, _saveSlots);
        _fx.Play(result.Moved > 0 ? Effects.Sfx.Withdraw : Effects.Sfx.Error);
        _status.Text = $"Retirados a la partida: {result.Moved}." + (result.Rejected > 0 ? $" {result.Rejected} no caben o no existen en este juego y siguen en el Box." : "");
        await RefreshBox();
    }

    /// <summary>Animates the visible Pokémon of an operation flying from one grid to the other.</summary>
    private void FlyBetween(List<Mon> mons, Button[] from, int fromBox, Button[] to)
    {
        var target = to[to.Length / 2 - 3].GlobalPosition;
        int n = 0;
        foreach (var m in mons.Where(m => m.Box == fromBox && m.Slot < from.Length).Take(30))
            Effects.Fly(_overlay, Sprite(m.Sprite), from[m.Slot].GlobalPosition, target, n++ * 0.02);
    }

    // ---------------------------------------------------------------- view

    private void ShowSave()
    {
        _saveTitle.Text = _save is { } s ? $"{s.Game} · {s.Sav.OT} · ID {s.Sav.TID16:00000}" : "Ninguna partida abierta";
        _saveBoxName.Text = _save is not { } v ? "Abre o arrastra una partida" : _saveBox < 0 ? v.BoxName(_saveBox) : $"{v.BoxName(_saveBox)}  ({_saveBox + 1}/{v.BoxCount})";
        _saveGrid.Columns = _saveMons.Length == 20 ? 5 : 6; // Gen 1-2 boxes hold 20
        FillSlots(_saveSlots, _saveMons, true);
        UpdateButtons();
    }

    private void FillSlots(Button[] slots, Mon?[] mons, bool isSave)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            var (b, m) = (slots[i], i < mons.Length ? mons[i] : null);
            b.Visible = !isSave || mons.Length == 0 || i < mons.Length;
            b.GetChild<TextureRect>(0).Texture = m is null ? null : Sprite(m.Sprite);
            b.Disabled = m is null ? isSave || _held.Count == 0 || !_realBoxes : isSave && m.Locked; // empty Box slots accept held Pokémon
            b.SetPressedNoSignal(m is not null && (isSave ? _selected.ContainsKey((m.Box, m.Slot)) : _boxSelected.ContainsKey(m.Id)));
            b.GetChild<Label>(1).Text = MarkText(m?.Marks ?? 0);
        }
    }

    private void UpdateButtons()
    {
        if (_depositSelected is null) return;
        _depositSelected.Text = $"Depositar selección ({_selected.Count})";
        _depositSelected.Disabled = _busy || _selected.Count == 0;
        _depositBox.Disabled = _depositAll.Disabled = _busy || _save is null;
        _depositBox.Text = _saveBox < 0 ? "Depositar equipo" : "Depositar caja";
        _selectActions.Text = $"Acciones ({_boxSelected.Count})";
        _selectActions.Disabled = _busy || _boxSelected.Count == 0;
    }

    private void ShowInfo(Mon? m)
    {
        if (m is null) return; // keep the last Pokémon on screen while hovering empty slots
        var sprite = Sprite(m.Sprite);
        if (_infoSprite.Texture != sprite) Effects.Pop(_infoSprite);
        _infoSprite.Texture = sprite;
        _infoName.Text = Title(m);
        string stat = m.Generation < 3 ? "DVs" : "IVs";
        List<string> lines =
        [
            $"{m.SpeciesName} · Nv. {m.Level}",
            m.NatureName is { Length: > 0 } ? $"Naturaleza: {m.NatureName}" : "",
            m.AbilityName is { Length: > 0 } ? $"Habilidad: {m.AbilityName}" : "",
            m.ItemName is { Length: > 0 } ? $"Objeto: {m.ItemName}" : "",
            $"EO: {m.OtName} · ID {m.Tid:00000}",
            $"Origen: {m.OriginGame}",
            m.MetLocationName is { Length: > 0 } ? $"Lugar: {m.MetLocationName}" : "",
            "",
            $"{stat}: {string.Join(" / ", m.IVs)}",
            $"{(m.Generation < 3 ? "Exp. base" : "EVs")}: {string.Join(" / ", m.EVs)}",
            "",
            .. m.MoveNames.Where(n => n.Length > 0).Select(n => $"• {n}"),
            m.Marks != 0 ? $"\nMarcas: {MarkText(m.Marks)}" : "",
            m.Locked ? "\nNo se puede depositar (ranura bloqueada o datos dañados)." : "",
        ];
        _infoText.Text = string.Join('\n', lines.Where((l, i) => l.Length > 0 || i is 7 or 10));
    }

    private const string MarkSymbols = "●▲■♥★◆";

    private static string MarkText(int marks) => string.Concat(MarkSymbols.Where((_, i) => (marks >> i & 1) != 0));

    private static string Title(Mon m) => (m.Egg ? "Huevo" : m.Nickname is { Length: > 0 } ? m.Nickname : m.SpeciesName)
                                          + m.Gender switch { 0 => " ♂", 1 => " ♀", _ => "" } + (m.Shiny ? " ★" : "");

    /// <summary>Opens the Box menu for one Pokémon or for the whole multi-selection.</summary>
    private void OpenMenu(List<Mon> targets)
    {
        if (targets.Count == 0 || _busy) return;
        _targets = targets;
        for (int i = 0; i < MarkSymbols.Length; i++) _marksMenu.SetItemChecked(i, targets.All(m => (m.Marks >> i & 1) != 0));
        _menu.SetItemDisabled(_menu.GetItemIndex(0), targets.Count != 1);
        _menu.SetItemDisabled(_menu.GetItemIndex(4), targets.Count != 1);
        _menu.SetItemDisabled(_menu.GetItemIndex(5), _save is not { CanReceive: true });
        _menu.Popup(new Rect2I((Vector2I)GetGlobalMousePosition(), Vector2I.Zero));
    }

    private void BoxSlotClicked(int index)
    {
        var m = index < _boxMons.Length ? _boxMons[index] : null;
        if (_held.Count > 0) DropHeld(index);
        else if (m is not null && (_selectToggle.ButtonPressed || Input.IsKeyPressed(Key.Ctrl)))
        {
            if (!_boxSelected.Remove(m.Id)) _boxSelected[m.Id] = m;
            _fx.Play(Effects.Sfx.Select);
            UpdateButtons();
        }
        else if (m is not null) OpenMenu(_boxSelected.ContainsKey(m.Id) ? [.. _boxSelected.Values] : [m]);
        _boxSlots[index].SetPressedNoSignal(m is not null && _boxSelected.ContainsKey(m.Id)); // the toggle look mirrors the selection
    }

    private void SelectVisible(bool on)
    {
        foreach (var m in _boxMons.OfType<Mon>())
            if (on) _boxSelected[m.Id] = m;
        if (!on) _boxSelected.Clear();
        FillSlots(_boxSlots, _boxMons, false);
        UpdateButtons();
    }

    /// <summary>Sets a marking on every target that lacks it, or clears it when all of them already have it.</summary>
    private void ToggleMark(int bit)
    {
        bool on = !_targets.All(m => (m.Marks >> bit & 1) != 0);
        _targets = [.. _targets.Select(m => m with { Marks = on ? m.Marks | 1 << bit : m.Marks & ~(1 << bit) })];
        _marksMenu.SetItemChecked(bit, on);
        foreach (var m in _targets)
        {
            if (_boxSelected.ContainsKey(m.Id)) _boxSelected[m.Id] = m;
            if (Array.FindIndex(_boxMons, x => x?.Id == m.Id) is >= 0 and var slot)
            {
                _boxMons[slot] = m;
                _boxSlots[slot].GetChild<Label>(1).Text = MarkText(m.Marks);
            }
        }
        // Tiny writes, chained so quick toggles reach SQLite in order without locking the UI.
        var marks = _targets.Select(m => (m.Id, m.Marks)).ToList();
        _markWrites = _markWrites.ContinueWith(_ =>
        {
            try { _db.SetMarks(marks); }
            catch (Exception e) { GD.PrintErr($"SetMarks: {e.Message}"); }
        });
    }

    private void PickUp(List<Mon> mons)
    {
        _held = mons;
        _status.Text = (mons.Count == 1 ? $"Llevas a {Title(mons[0])}" : $"Llevas {mons.Count} Pokémon") + ": haz clic en la ranura de destino (puedes cambiar de caja). Clic derecho o Esc para cancelar.";
        _fx.Play(Effects.Sfx.Select);
        _ = GoToBox(mons[0]);
    }

    private void CancelHold()
    {
        if (_held.Count == 0) return;
        (_held, _status.Text) = ([], "Movimiento cancelado.");
        FillSlots(_boxSlots, _boxMons, false);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("ui_cancel")) CancelHold();
    }

    private void DropHeld(int slot)
    {
        if (_held.Count == 0 || !_realBoxes) return;
        var held = _held;
        _held = [];
        MoveTo([.. held.Select(m => m.Id)], slot);
    }

    /// <summary>
    /// Moves Box Pokémon to the visible box. One Pokémon lands exactly on the slot (swapping with its occupant);
    /// several fill the free slots from that slot onwards.
    /// </summary>
    private async void MoveTo(List<long> ids, int slot)
    {
        int target = _boxPage * Slots + slot;
        if (await Run(() => { if (ids.Count == 1) _db.Move(ids[0], target); else _db.MoveMany(ids, target); }, "No se pudo mover"))
        {
            _status.Text = ids.Count == 1 ? "Pokémon movido." : $"{ids.Count} Pokémon movidos.";
            _fx.Play(Effects.Sfx.Move);
            if (ids.Count > 1) _boxSelected.Clear();
        }
        await RefreshBox();
        Effects.Pop(_boxSlots[slot]);
    }

    /// <summary>Clears the filters and shows the real box that holds the Pokémon.</summary>
    private Task GoToBox(Mon m)
    {
        _search.Text = "";
        _gameFilter.Select(0);
        _sort.Select(0);
        _legality.Select(0);
        _shinyOnly.SetPressedNoSignal(false);
        _markedOnly.SetPressedNoSignal(false);
        return RefreshBox(m.Pos);
    }

    private async void Release(List<Mon> mons)
    {
        if (!await Run(() => { _markWrites.Wait(); _db.Release(mons.Select(m => m.Id)); }, "No se pudo liberar")) return;
        foreach (var m in mons) _boxSelected.Remove(m.Id);
        _status.Text = mons.Count == 1 ? $"{Title(mons[0])} ha sido liberado." : $"{mons.Count} Pokémon liberados.";
        _fx.Play(Effects.Sfx.Release);
        await RefreshBox();
    }

    private async void ChangeLanguage(string code)
    {
        Mon?[] saveMons = _saveMons;
        if (!await Run(() =>
            {
                SaveService.Language = code;
                _db.SetSetting("language", code);
                _db.Relocalize(); // stored names follow the chosen language too
                if (_save is { } save) saveMons = save.ReadBox(_saveBox);
            }, "No se pudo cambiar el idioma")) return;
        _saveMons = saveMons;
        _selected.Clear();
        _boxSelected.Clear();
        ShowSave();
        _status.Text = "Idioma de los nombres cambiado.";
        await RefreshBox();
    }

    private async void ShowStats()
    {
        List<(string Title, List<(string Label, int Count)> Rows)> groups = [];
        if (!await Run(() => groups = _db.Stats(), "No se pudieron calcular las estadísticas")) return;
        var sb = new StringBuilder();
        foreach (var (title, rows) in groups)
        {
            sb.Append($"\n[b][color=#7aa2ff]{title}[/color][/b]\n[table=3]");
            int max = Math.Max(1, rows.Count == 0 ? 1 : rows.Max(r => r.Count));
            foreach (var (label, count) in rows) // "Resumen" mixes unrelated totals, so only the other groups get bars
                sb.Append($"[cell][color=#8a94a8]{label.Replace("[", "[lb]")}  [/color][/cell][cell]{count}  [/cell][cell][color=#7aa2ff]{(title == "Resumen" ? "" : new string('█', Math.Max(1, count * 28 / max)))}[/color][/cell]");
            sb.Append("[/table]\n");
        }
        _statsText.Text = sb.ToString();
        _stats.PopupCentered();
    }

    private async void Reorder(int order)
    {
        if (!await Run(() => { _markWrites.Wait(); _db.Reorder(order); }, "No se pudieron ordenar las cajas")) return;
        _status.Text = $"Cajas ordenadas: {BoxDatabase.Orders[order]}. La disposición anterior queda en pokemonbox.sqlite.antes-de-ordenar.bak.";
        _fx.Play(Effects.Sfx.Move);
        _boxPage = 0;
        await RefreshBox();
        Effects.FadeIn(_boxSlots[0].GetParent<Control>());
    }

    /// <summary>Full data sheet in a dialog (BBCode), for Pokémon in the save (right click) or in the Box (menu).</summary>
    private void ShowDetails(Mon m)
    {
        static string Esc(string text) => text.Replace("[", "[lb]");
        var sb = new StringBuilder();
        void Section(string title) => sb.Append($"\n[b][color=#7aa2ff]{title}[/color][/b]\n");
        void Row(string key, object? value) { if (value is not (null or "")) sb.Append($"[color=#8a94a8]{key}:[/color] {Esc(value.ToString()!)}\n"); }

        Section("General");
        Row("Especie", m.SpeciesName + (m.Form != 0 ? $" (forma {m.Form})" : ""));
        Row("Mote", m.IsNicknamed ? m.Nickname : "");
        Row("Nivel", $"{m.Level}  ·  Exp. {m.Exp}");
        Row("Naturaleza", m.NatureName);
        Row("Habilidad", m.AbilityName);
        Row("Objeto", m.ItemName);
        Row("Poder Oculto", m.HiddenPower);
        Row("Amistad", m.Friendship);
        Row("Pokérus", m.Pokerus switch { 1 => "Infectado", 2 => "Curado", _ => "" });
        Row("Marcas", MarkText(m.Marks));

        Section("Origen");
        Row("EO", $"{m.OtName} {(m.OtGender == 1 ? "♀" : "♂")}  ·  ID {m.Tid:00000}  ·  SID {m.Sid:00000}");
        Row("Juego", m.OriginGame);
        Row("Ball", m.BallName);
        Row("Encuentro", string.Join("  ·  ", ((string[])[m.MetLocationName, m.MetLevel > 0 ? $"Nv. {m.MetLevel}" : "", m.MetDate]).Where(x => x.Length > 0)));
        Row("Encuentro original", m.OriginalMet != m.MetLocationName ? m.OriginalMet : "");
        Row("Huevo", string.Join("  ·  ", ((string[])[m.EggLocationName, m.EggDate]).Where(x => x.Length > 0)));

        Section("Estadísticas");
        bool old = m.Generation < 3;
        sb.Append($"[table=4][cell][/cell][cell]  Valor  [/cell][cell]  {(old ? "DV" : "IV")}  [/cell][cell]  {(old ? "Exp. base" : "EV")}  [/cell]");
        string[] names = ["PS", "Ataque", "Defensa", "At. Esp.", "Def. Esp.", "Velocidad"];
        for (int i = 0; i < 6; i++)
            sb.Append($"[cell][color=#8a94a8]{names[i]}[/color][/cell][cell]  {m.Stats[i]}[/cell][cell]  {m.IVs[i]}[/cell][cell]  {m.EVs[i]}[/cell]");
        sb.Append("[/table]\n");

        Section("Movimientos");
        for (int i = 0; i < 4; i++)
            if (m.MoveNames[i].Length > 0)
                sb.Append($"• {Esc(m.MoveNames[i])}  [color=#8a94a8]PP {m.PP[i]}{(m.PPUps[i] > 0 ? $"  ·  Más PP ×{m.PPUps[i]}" : "")}[/color]\n");

        if (m.RibbonCount > 0)
        {
            Section($"Cintas ({m.RibbonCount})");
            sb.Append(Esc(m.Ribbons)).Append('\n');
        }

        Section("Legalidad (análisis de PKHeX)");
        sb.Append(m.Legal ? "[color=#6fcf97]Legal[/color]\n" : $"[color=#eb7a7a]{Esc(m.LegalityReport)}[/color]\n");

        Section("Datos técnicos");
        Row("Formato", $"{m.Format}  ·  {m.Data.Length} bytes" + (m.OriginalFormat is { Length: > 0 } of && of != m.Format ? $"  ·  convertido desde {of} (Gen {m.OriginalGeneration})" : ""));
        Row("PID", $"{m.Pid:X8}");
        Row("Constante de encriptación", m.Generation >= 6 ? $"{m.EncryptionConstant:X8}" : "");
        Row("SHA-256", m.Hash);

        (_details.Title, _detailsSprite.Texture, _detailsText.Text) = (Title(m), Sprite(m.Sprite), sb.ToString());
        _details.PopupCentered();
    }

    private Texture2D Sprite(string name)
    {
        if (_sprites.TryGetValue(name, out var cached)) return cached;
        const string dir = "res://Sprites/pokemon/";
        var path = $"{dir}{name}.png";
        if (!ResourceLoader.Exists(path)) path = $"{dir}{name.TrimEnd('s')}.png"; // no shiny variant
        if (!ResourceLoader.Exists(path)) path = $"{dir}b_unknown.png";
        return _sprites[name] = GD.Load<Texture2D>(path);
    }

    // ---------------------------------------------------------------- layout

    private void BuildUi()
    {
        Theme = BuildTheme();
        var background = new TextureRect
        {
            Texture = new GradientTexture2D { Gradient = new Gradient { Colors = [Bg, new("131a28")] }, FillTo = new(0, 1) },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(background);
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var margin = new MarginContainer();
        foreach (var side in (string[])["left", "right", "top", "bottom"]) margin.AddThemeConstantOverride("margin_" + side, 18);
        AddChild(margin);
        margin.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var root = Add(margin, new VBoxContainer());
        root.AddThemeConstantOverride("separation", 12);

        // Header
        var header = Add(root, new HBoxContainer());
        header.AddThemeConstantOverride("separation", 10);
        Add(header, Text("Pokémon Box", 22, Ink)).SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _sound = Add(header, new Button { Text = "Sonido", ToggleMode = true, ButtonPressed = true, FocusMode = FocusModeEnum.None, TooltipText = "Activar o silenciar los sonidos" });
        _sound.Toggled += on =>
        {
            _fx.Muted = !on;
            Task.Run(() => _db.SetSetting("sound", on ? "1" : "0"));
        };
        _language = Add(header, Quiet(new OptionButton { TooltipText = "Idioma de los nombres de Pokémon, movimientos, objetos…" }));
        foreach (var name in (string[])["Español", "English", "Français", "Italiano", "Deutsch", "日本語", "한국어", "中文"]) _language.AddItem(name);
        _language.ItemSelected += i => ChangeLanguage(SaveService.Languages[i]);
        Add(header, Pill("Estadísticas", ShowStats));
        Add(header, Pill("Ordenar cajas", () => _order.PopupCentered()));
        Add(header, Pill("Carpeta del Box", () => OS.ShellOpen(BoxDir))).TooltipText = _db.Path;
        _packages = Add(header, Pill("Actualizar paquetes", UpdatePackages));
        _packages.TooltipText = "Busca versiones estables nuevas de los paquetes NuGet (PKHeX.Core, SQLite) y las aplica al proyecto";
        Add(header, Primary(Pill("Abrir partida…", () => _fileDialog.PopupCentered(new Vector2I(900, 600)))));

        // Three columns
        var columns = Add(root, new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill });
        columns.AddThemeConstantOverride("separation", 14);

        var savePanel = Panel(columns);
        _saveTitle = Add(savePanel, Text("", 15, Ink));
        _saveTitle.ClipText = true;
        (_saveBoxName, _saveGrid) = BoxView(savePanel, _saveSlots, true, MoveSaveBox);
        _depositSelected = Add(savePanel, Primary(Pill("", () => AskDeposit(0))));
        var actions = Add(savePanel, new HBoxContainer());
        actions.AddThemeConstantOverride("separation", 8);
        _depositBox = Add(actions, Pill("Depositar caja", () => AskDeposit(1)));
        _depositAll = Add(actions, Pill("Depositar todo", () => AskDeposit(2)));
        _depositBox.SizeFlagsHorizontal = _depositAll.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        var infoPanel = Panel(columns);
        infoPanel.GetParent<Control>().SizeFlagsHorizontal = SizeFlags.ExpandFill;
        infoPanel.CustomMinimumSize = new(190, 0);
        _infoSprite = Add(infoPanel, new TextureRect
        {
            CustomMinimumSize = new(136, 112), StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, TextureFilter = TextureFilterEnum.Nearest,
        });
        _infoName = Add(infoPanel, Text("", 18, Ink));
        (_infoName.HorizontalAlignment, _infoName.ClipText) = (HorizontalAlignment.Center, true);
        _infoText = Add(infoPanel, Text("Pasa el cursor por un Pokémon para ver sus datos.\n\nClic en un Pokémon del Box: Datos, Marcar, Mover, Retirar o Liberar.\n\nCtrl + clic o «Selección»: elegir varios.\n\nClic derecho en uno de la partida: Datos.", 13, Ink));
        _infoText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _infoText.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        // Inside a scroll area so a long sheet never makes the whole window taller.
        var infoScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        _infoText.Reparent(Add(infoPanel, infoScroll));

        var boxPanel = Panel(columns);
        var checks = Add(boxPanel, new HBoxContainer());
        _boxTotal = Add(checks, Text("", 15, Ink));
        _boxTotal.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var filters = Add(boxPanel, new GridContainer { Columns = 2 });
        filters.AddThemeConstantOverride("h_separation", 8);
        _search = Add(filters, new LineEdit { PlaceholderText = "Buscar especie, mote o EO…", MaxLength = 64, ClearButtonEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _search.TextChanged += _ => FilterChanged();
        _sort = Add(filters, Quiet(new OptionButton()));
        foreach (var name in (string[])["Orden de depósito", "Nº de Pokédex", "Nivel", "Nombre"]) _sort.AddItem(name);
        _sort.ItemSelected += _ => FilterChanged();
        _shinyOnly = Add(checks, new Button { Text = "★", ToggleMode = true, TooltipText = "Solo variocolores" });
        _markedOnly = Add(checks, new Button { Text = "Marcados", ToggleMode = true, TooltipText = "Solo Pokémon con alguna marca" });
        foreach (var check in (Button[])[_shinyOnly, _markedOnly])
        {
            check.FocusMode = FocusModeEnum.None;
            check.Toggled += _ => FilterChanged();
        }
        _gameFilter = Add(filters, Quiet(new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true }));
        _gameFilter.AddItem("Todas las partidas", 0);
        _gameFilter.ItemSelected += _ => FilterChanged();
        _legality = Add(filters, Quiet(new OptionButton { TooltipText = "Legalidad según PKHeX, calculada sobre el Pokémon original" }));
        foreach (var name in (string[])["Todos", "Solo legales", "Solo ilegales"]) _legality.AddItem(name);
        _legality.ItemSelected += _ => FilterChanged();
        (_boxName, _) = BoxView(boxPanel, _boxSlots, false, MoveBoxPage);
        (_boxName.MouseFilter, _boxName.TooltipText, _boxName.MouseDefaultCursorShape) = (MouseFilterEnum.Stop, "Clic para cambiar el nombre de la caja", CursorShape.PointingHand);
        _boxName.GuiInput += e =>
        {
            if (e is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } || !_realBoxes || _busy) return;
            _renameEdit.Text = _boxTitle;
            _rename.PopupCentered();
            _renameEdit.GrabFocus();
        };
        var selection = Add(boxPanel, new HBoxContainer());
        selection.AddThemeConstantOverride("separation", 6);
        _selectToggle = Add(selection, Quiet(new Button { Text = "Selección", ToggleMode = true, TooltipText = "Con esto activo, cada clic añade o quita un Pokémon de la selección (también Ctrl + clic)" }));
        Add(selection, Pill("Caja", () => SelectVisible(true))).TooltipText = "Seleccionar todos los Pokémon visibles";
        Add(selection, Pill("Nada", () => SelectVisible(false))).TooltipText = "Vaciar la selección";
        _selectActions = Add(selection, Primary(Pill("", () => OpenMenu([.. _boxSelected.Values]))));
        _selectActions.SizeFlagsHorizontal = SizeFlags.ExpandFill;

        _status = Add(root, Text("Abre una partida de Gen 1 a Gen 7 (.sav, .dsv, main…) o arrástrala a la ventana.", 13, Muted));
        (_status.ClipText, _status.TextOverrunBehavior) = (true, TextServer.OverrunBehavior.TrimEllipsis);

        _fileDialog = Add(this, new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true, Title = "Abrir partida",
        });
        _fileDialog.FileSelected += OpenSave;
        _confirm = Add(this, new ConfirmationDialog { Title = "Depositar en el Box", OkButtonText = "Depositar", CancelButtonText = "Cancelar" });
        _confirm.Confirmed += () => _onConfirm();

        // Click menu for Box Pokémon: Datos / Marcar / Liberar
        _marksMenu = new PopupMenu { HideOnCheckableItemSelection = false };
        foreach (char mark in MarkSymbols) _marksMenu.AddCheckItem(mark.ToString());
        _marksMenu.IndexPressed += i => ToggleMark((int)i);
        _menu = Add(this, new PopupMenu());
        _menu.AddItem("Datos", 0);
        _menu.AddSubmenuNodeItem("Marcar", _marksMenu, 1);
        _menu.AddItem("Mover", 3);
        _menu.AddItem("Ir a su caja", 4);
        _menu.AddItem("Retirar a la partida (Gen 7)", 5);
        _menu.AddItem("Liberar", 2);
        _menu.IdPressed += id =>
        {
            if (_targets is not [var m, ..] targets) return;
            string who = targets.Count == 1 ? $"a {Title(m)}" : $"{targets.Count} Pokémon";
            if (id == 0) ShowDetails(m);
            else if (id == 3) PickUp(targets);
            else if (id == 4) _ = GoToBox(m);
            else if (id == 5 && _save is { CanReceive: true } save) Confirm("Retirar a la partida", "Retirar", () => Withdraw(save, targets), $"Vas a retirar {who} a la partida abierta.\n\nSaldrán del Box y se escribirán en los huecos libres de la partida,\na partir de la caja que estás viendo. La partida se guarda.\n\nAntes se crea una copia (.bak) junto al archivo.");
            else if (id == 2) Confirm("Liberar Pokémon", "Liberar", () => Release(targets), $"Vas a liberar {who}.\n\nSe borrarán del Box para siempre.\nSolo seguirían existiendo en un .bak de la partida, si lo conservas.");
        };

        _order = Add(this, new ConfirmationDialog { Title = "Ordenar cajas", OkButtonText = "Ordenar", CancelButtonText = "Cancelar" });
        var orderBox = Add(_order, new VBoxContainer());
        Add(orderBox, new Label { Text = "Recoloca todo el Box sin huecos según este criterio.\nLa disposición actual se guarda antes en un .bak." });
        _orderBy = Add(orderBox, new OptionButton());
        foreach (var name in BoxDatabase.Orders) _orderBy.AddItem(name);
        _order.Confirmed += () => Reorder(_orderBy.Selected);

        _stats = Add(this, new AcceptDialog { Title = "Estadísticas del Box", OkButtonText = "Cerrar", Size = new(620, 640) });
        _statsText = Add(_stats, new RichTextLabel { BbcodeEnabled = true, CustomMinimumSize = new(580, 520) });

        _overlay = Add(this, new Control { MouseFilter = MouseFilterEnum.Ignore });
        _overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _fx = Add(this, new Effects());

        _rename = Add(this, new ConfirmationDialog { Title = "Nombre de la caja", OkButtonText = "Guardar", CancelButtonText = "Cancelar" });
        _renameEdit = Add(_rename, new LineEdit { MaxLength = 24, CustomMinimumSize = new(280, 0), PlaceholderText = "Vacío = nombre por defecto" });
        _rename.RegisterTextEnter(_renameEdit);
        _rename.Confirmed += async () =>
        {
            var (box, name) = (_boxPage, _renameEdit.Text.Trim());
            if (await Run(() => _db.RenameBox(box, name), "No se pudo renombrar la caja")) await RefreshBox();
        };

        _details = Add(this, new AcceptDialog { OkButtonText = "Cerrar", Size = new(560, 640) });
        var detailsBox = Add(_details, new VBoxContainer());
        _detailsSprite = Add(detailsBox, new TextureRect { CustomMinimumSize = new(136, 112), StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize });
        _detailsText = Add(detailsBox, new RichTextLabel { BbcodeEnabled = true, CustomMinimumSize = new(520, 440), SizeFlagsVertical = SizeFlags.ExpandFill, SelectionEnabled = true });
    }

    /// <summary>Box name with ◀ ▶ navigation on top of a 6x5 slot grid.</summary>
    private (Label Name, GridContainer Grid) BoxView(Container parent, Button[] slots, bool isSave, Action<int> move)
    {
        var nav = Add(parent, new HBoxContainer());
        Add(nav, Pill("◀", () => move(-1)));
        var name = Add(nav, Text("", 14, Ink));
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.HorizontalAlignment = HorizontalAlignment.Center;
        Add(nav, Pill("▶", () => move(1)));

        int columns = isSave ? 6 : 10, rows = slots.Length / columns; // game boxes are 6x5, Box boxes 10x6
        var holder = Add(parent, new CenterContainer { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new(columns * (SlotSize + SlotGap) - SlotGap, rows * (SlotSize + SlotGap) - SlotGap) });
        var grid = Add(holder, new GridContainer { Columns = columns });
        grid.AddThemeConstantOverride("h_separation", SlotGap);
        grid.AddThemeConstantOverride("v_separation", SlotGap);
        for (int i = 0; i < slots.Length; i++)
        {
            int index = i; // captured per slot
            var b = slots[i] = Add(grid, new Button
            {
                CustomMinimumSize = new(SlotSize, SlotSize), ToggleMode = true, FocusMode = FocusModeEnum.None, Disabled = true,
            });
            // The 68x56 sprite is a child, not the button icon, so it can overhang the narrower slot at its native size.
            Add(b, new TextureRect { Position = new((SlotSize - 68) / 2, (SlotSize - 56) / 2), Size = new(68, 56), StretchMode = TextureRect.StretchModeEnum.KeepCentered, MouseFilter = MouseFilterEnum.Ignore });
            b.ThemeTypeVariation = "Slot";
            var marks = Add(b, Text("", 9, Accent.Lightened(0.3f)));
            (marks.Position, marks.MouseFilter) = (new(3, 0), MouseFilterEnum.Ignore);
            Mon? Current() => (isSave ? _saveMons : _boxMons) is var mons && index < mons.Length ? mons[index] : null;
            b.MouseEntered += () => ShowInfo(Current());
            if (isSave)
            {
                b.Toggled += on => Select(index, on);
                b.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } && Current() is { } m) ShowDetails(m); };
            }
            else
            {
                b.Pressed += () => BoxSlotClicked(index);
                b.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right }) CancelHold(); };
                // Drag and drop inside the visible box; "Mover" covers moves between boxes.
                b.SetDragForwarding(
                    Callable.From<Vector2, Variant>(_ =>
                    {
                        if (!_realBoxes || _busy || Current() is not { } m) return default;
                        b.SetDragPreview(new TextureRect { Texture = Sprite(m.Sprite) });
                        return m.Id;
                    }),
                    Callable.From<Vector2, Variant, bool>((_, data) => _realBoxes && data.VariantType == Variant.Type.Int),
                    Callable.From<Vector2, Variant>((_, data) => MoveTo([data.AsInt64()], index)));
            }
        }
        return (name, grid);
    }

    private void Select(int index, bool on)
    {
        if (_saveMons[index] is not { } m) return;
        if (on) _selected[(m.Box, m.Slot)] = m;
        else _selected.Remove((m.Box, m.Slot));
        _fx.Play(Effects.Sfx.Select);
        UpdateButtons();
    }

    // ---------------------------------------------------------------- small UI helpers

    private static T Add<T>(Node parent, T child) where T : Node
    {
        parent.AddChild(child);
        return child;
    }

    private static StyleBoxFlat Flat(Color bg, int radius, Color? border = null, int marginX = 2, int marginY = -1, int width = 1)
    {
        var box = new StyleBoxFlat { BgColor = bg, BorderColor = border ?? Colors.Transparent, AntiAliasing = true };
        box.SetCornerRadiusAll(radius);
        box.SetBorderWidthAll(border is null ? 0 : width);
        (box.ContentMarginLeft, box.ContentMarginRight) = (marginX, marginX);
        (box.ContentMarginTop, box.ContentMarginBottom) = (marginY < 0 ? marginX : marginY, marginY < 0 ? marginX : marginY);
        return box;
    }

    /// <summary>One theme for the whole app, dialogs and menus included (they inherit it from the root control).</summary>
    private static Theme BuildTheme()
    {
        var t = new Theme
        {
            // Native UI font of each OS; the engine font is the fallback when none of these exist.
            DefaultFont = new SystemFont { FontNames = ["Inter", "Segoe UI", "SF Pro Text", "Helvetica Neue", "Noto Sans"], Antialiasing = TextServer.FontAntialiasing.Lcd },
            DefaultFontSize = 14,
        };
        string[] fontStates = ["font_color", "font_hover_color", "font_pressed_color", "font_focus_color", "font_hover_pressed_color"];
        void Buttons(string type, int radius, int mx, int my, Color normal, Color hover, Color pressed, Color disabled, Color? line, Color pressedLine, Color text)
        {
            t.SetStylebox("normal", type, Flat(normal, radius, line, mx, my));
            t.SetStylebox("hover", type, Flat(hover, radius, line is null ? null : Accent, mx, my));
            t.SetStylebox("pressed", type, Flat(pressed, radius, pressedLine, mx, my));
            t.SetStylebox("hover_pressed", type, Flat(pressed.Lightened(0.08f), radius, pressedLine, mx, my));
            t.SetStylebox("disabled", type, Flat(disabled, radius, line is null ? null : Line with { A = 0.5f }, mx, my));
            t.SetStylebox("focus", type, new StyleBoxEmpty());
            foreach (var state in fontStates) t.SetColor(state, type, text);
            t.SetColor("font_disabled_color", type, Muted with { A = 0.55f });
        }
        var tint = Accent with { A = 0.22f };
        Buttons("Button", 8, 14, 7, Raised, Raised.Lightened(0.06f), tint, Surface, Line, Accent, Ink);
        Buttons("OptionButton", 8, 12, 7, Raised, Raised.Lightened(0.06f), Raised, Surface, Line, Line, Ink);
        t.SetTypeVariation("Primary", "Button");
        Buttons("Primary", 8, 14, 7, Accent, Accent.Lightened(0.12f), Accent.Darkened(0.12f), Raised, null, Accent, Colors.White);
        t.SetTypeVariation("Slot", "Button");
        Buttons("Slot", 8, 2, 2, Raised, Raised.Lightened(0.1f), tint, new Color("121722"), Line with { A = 0.6f }, Accent, Ink);

        t.SetColor("font_color", "Label", Ink);
        t.SetColor("default_color", "RichTextLabel", Ink);
        t.SetStylebox("normal", "LineEdit", Flat(Bg, 8, Line, 12, 7));
        t.SetStylebox("focus", "LineEdit", Flat(Bg, 8, Accent, 12, 7));
        foreach (var (name, color) in ((string, Color)[])[("font_color", Ink), ("caret_color", Ink), ("font_placeholder_color", Muted with { A = 0.7f }), ("clear_button_color", Muted), ("selection_color", tint)])
            t.SetColor(name, "LineEdit", color);

        t.SetStylebox("panel", "PopupMenu", Shadowed(Flat(Raised, 8, Line, 6)));
        t.SetStylebox("hover", "PopupMenu", Flat(tint, 6));
        foreach (var (name, color) in ((string, Color)[])[("font_color", Ink), ("font_hover_color", Colors.White), ("font_disabled_color", Muted with { A = 0.5f })])
            t.SetColor(name, "PopupMenu", color);
        t.SetConstant("v_separation", "PopupMenu", 8);
        t.SetStylebox("panel", "TooltipPanel", Flat(Raised, 6, Line, 8, 5));
        t.SetColor("font_color", "TooltipLabel", Ink);

        // Embedded dialogs: the border box also paints the title bar through its top expand margin.
        var window = Shadowed(Flat(Surface, 10, Line, 0));
        (window.ExpandMarginLeft, window.ExpandMarginRight, window.ExpandMarginBottom, window.ExpandMarginTop) = (10, 10, 10, 38);
        t.SetStylebox("embedded_border", "Window", window);
        t.SetStylebox("embedded_unfocused_border", "Window", window);
        t.SetStylebox("panel", "AcceptDialog", Flat(Surface, 0, marginX: 8));
        t.SetColor("title_color", "Window", Ink);
        t.SetConstant("title_height", "Window", 38);
        t.SetFontSize("title_font_size", "Window", 14);

        var grabber = Flat(Line, 4);
        t.SetStylebox("scroll", "VScrollBar", Flat(Colors.Transparent, 4, marginX: 3));
        foreach (var state in (string[])["grabber", "grabber_highlight", "grabber_pressed"]) t.SetStylebox(state, "VScrollBar", grabber);
        return t;
    }

    private static StyleBoxFlat Shadowed(StyleBoxFlat box)
    {
        (box.ShadowColor, box.ShadowSize, box.ShadowOffset) = (new Color(0, 0, 0, 0.35f), 14, new Vector2(0, 4));
        return box;
    }

    private static Label Text(string text, int size, Color color)
    {
        var label = new Label { Text = text };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private static Button Pill(string text, Action onPressed)
    {
        var b = Quiet(new Button { Text = text });
        b.Pressed += onPressed;
        return b;
    }

    /// <summary>Mouse-only control: no keyboard focus ring.</summary>
    private static T Quiet<T>(T b) where T : Button
    {
        b.FocusMode = FocusModeEnum.None;
        return b;
    }

    /// <summary>Marks the main action of a group with the accent colour.</summary>
    private static Button Primary(Button b)
    {
        b.ThemeTypeVariation = "Primary";
        return b;
    }

    /// <summary>Bordered card; returns the VBox to fill.</summary>
    private static VBoxContainer Panel(Container parent)
    {
        var card = Add(parent, new PanelContainer());
        card.AddThemeStyleboxOverride("panel", Shadowed(Flat(Surface, 12, Line, 16)));
        var content = Add(card, new VBoxContainer());
        content.AddThemeConstantOverride("separation", 10);
        return content;
    }
}
