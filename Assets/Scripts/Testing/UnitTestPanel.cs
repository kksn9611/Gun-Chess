using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

/// <summary>
/// Mouse and keyboard front-end of UnitTestBench. Holds no test logic of its own.
/// </summary>
[RequireComponent(typeof(UIDocument))]
public class UnitTestPanel : MonoBehaviour
{
    [SerializeField] private UnitTestBench bench;
    [SerializeField] private UnitTestCamera testCamera;

    private static readonly float[] Speeds = { 0.25f, 0.5f, 1f, 2f, 4f };
    private static readonly Color SelectedColor = new Color(1f, 0.75f, 0.2f);
    private static readonly Color HoverColor = new Color(0.4f, 0.8f, 1f);
    private const long RefreshMs = 100;
    private const float MessageSeconds = 4f;

    private VisualElement root;
    private ListView catalogList, lineupList;
    private RadioButtonGroup teamGroup, speedGroup;
    private OptionFields brushOptions, selectedOptions;
    private VisualElement details;
    private Label selectedName, selectedStats, status, message;
    private Button startButton, pauseButton;
    private FloatField amountField;

    private Camera cam;
    private List<UnitData> shownUnits = new();
    private int selectedId = -1;
    private int draggedId = -1;
    private bool orbiting;                     // a camera drag that began on the board may cross the panel
    private TileScript selectedMark, hoverMark; // tiles with a lit overlay
    private float messageUntil;

    private void Awake() => cam = testCamera.GetComponent<Camera>();

    private void OnEnable()
    {
        root = GetComponent<UIDocument>().rootVisualElement;
        root.pickingMode = PickingMode.Ignore;
        root.Query<Button>().ForEach(button => button.focusable = false); // Space must not press the last clicked button

        BindCatalog();
        BindBattleBar();
        BindLineup();
        BindDetails();
        bench.OnLineupChanged += OnLineupChanged;
        root.schedule.Execute(Refresh).Every(RefreshMs);
    }

    private void OnDisable() => bench.OnLineupChanged -= OnLineupChanged;

    // Unit Catalog //

    private void BindCatalog()
    {
        catalogList = root.Q<ListView>("catalog");
        catalogList.fixedItemHeight = 24;
        catalogList.makeItem = () => Row("entry");
        catalogList.bindItem = (row, i) =>
        {
            UnitData data = shownUnits[i];
            ((Label)row[0]).text = data.name;
            ((Label)row[1]).text = $"{data.unitName}  R{data.attRange:0}";
            row.tooltip = data.skill != null ? data.skill.name : "No skill";
        };
        catalogList.itemsChosen += _ => AddToFreeTile(); // double click

        TextField search = root.Q<TextField>("search");
        search.RegisterValueChangedCallback(e => ShowCatalog(e.newValue));
        ShowCatalog(null);

        teamGroup = root.Q<RadioButtonGroup>("team");
        brushOptions = new OptionFields(root.Q("brush-options"), null);
        root.Q<Button>("add").clicked += AddToFreeTile;
    }

    private void ShowCatalog(string filter)
    {
        shownUnits = bench.Search(filter).ToList();
        catalogList.itemsSource = shownUnits;
        catalogList.ClearSelection();
        catalogList.Rebuild();
    }

    private UnitData BrushUnit => catalogList.selectedItem as UnitData;

    private void AddToFreeTile() => Place(new Vector2Int(-1, -1));

    private void Place(Vector2Int coord) => ChangeLineup(() =>
    {
        if (BrushUnit == null) throw new InvalidOperationException("Pick a unit from the list first");
        var spec = new TestUnitSpec { unit = BrushUnit.name, team = teamGroup.value == 1 ? Team.Enemy : Team.Player, Coord = coord };
        brushOptions.Write(spec);
        Select(bench.Add(spec).id);
    });

    // Battle Bar //

    private void BindBattleBar()
    {
        startButton = root.Q<Button>("start");
        pauseButton = root.Q<Button>("pause");
        status      = root.Q<Label>("status");
        message     = root.Q<Label>("message");
        startButton.clicked += StartOrReset;
        pauseButton.clicked += TogglePause;
        root.Q<Button>("restart").clicked    += Restart;
        root.Q<Button>("board-view").clicked += testCamera.ShowBoard;
        root.Q<Button>("clear").clicked      += () => ChangeLineup(() => bench.SetLineup(Array.Empty<TestUnitSpec>()));

        speedGroup = root.Q<RadioButtonGroup>("speed");
        speedGroup.choices = Speeds.Select(speed => $"{speed}x");
        speedGroup.RegisterValueChangedCallback(e => { if (e.newValue >= 0) bench.Speed = Speeds[e.newValue]; });
    }

    private void StartOrReset() => Try(() =>
    {
        if (bench.Phase == BattleManager.Phase.Preparation) bench.StartBattle();
        else bench.ResetBoard();
    });

    private void Restart() => Try(() =>
    {
        bench.ResetBoard();
        bench.StartBattle();
    });

    private void TogglePause() => bench.Paused = !bench.Paused;

    // Lineup //

    private void BindLineup()
    {
        lineupList = root.Q<ListView>("lineup");
        lineupList.fixedItemHeight = 44;
        lineupList.makeItem = () => Row("unit");
        lineupList.bindItem = BindLineupRow;
        lineupList.selectionChanged += items => { if (items.FirstOrDefault() is TestUnitSpec spec) Select(spec.id); };
    }

    private void BindLineupRow(VisualElement row, int i)
    {
        TestUnitSpec spec = bench.Lineup[i];
        bool spawned = bench.TryGetUnit(spec.id, out TestUnit test);
        row.EnableInClassList("unit--player", spec.team == Team.Player);
        row.EnableInClassList("unit--enemy", spec.team == Team.Enemy);
        row.EnableInClassList("unit--dead", spawned && test.IsDead);
        ((Label)row[0]).text = $"#{spec.id}  {spec.unit}";
        if (!spawned) { ((Label)row[1]).text = "not spawned"; return; }

        float time = test.IsDead ? test.DeathTime : bench.BattleTime;
        float dps = time > 0f ? test.DamageDealt / time : 0f;
        ((Label)row[1]).text = $"HP {test.Unit.Stats.CurrentHp:0}   DPS {dps:0.0}   dealt {test.DamageDealt:0}   taken {test.DamageTaken:0}   casts {test.Casts}";
    }

    private void OnLineupChanged()
    {
        lineupList.itemsSource = bench.Lineup.ToList();
        lineupList.Rebuild();
        Select(selectedId);
    }

    private void Select(int id)
    {
        int index = bench.Lineup.ToList().FindIndex(spec => spec.id == id);
        selectedId = index >= 0 ? id : -1;
        lineupList.SetSelectionWithoutNotify(index >= 0 ? new[] { index } : Array.Empty<int>());
        if (index >= 0) selectedOptions.Read(bench.Lineup[index]);
        RefreshDetails();
    }

    // Selected Unit //

    private void BindDetails()
    {
        details         = root.Q("details");
        selectedName    = root.Q<Label>("selected-name");
        selectedStats   = root.Q<Label>("selected-stats");
        amountField     = root.Q<FloatField>("amount");
        selectedOptions = new OptionFields(root.Q("selected-options"), EditSelected);

        BindEffect("damage", TestEffect.Damage);
        BindEffect("heal", TestEffect.Heal);
        BindEffect("shield", TestEffect.Shield);
        BindEffect("mp", TestEffect.Mp);
        BindEffect("stun", TestEffect.Stun);
        BindEffect("kill", TestEffect.Kill);
        root.Q<Button>("focus").clicked  += FocusSelected;
        root.Q<Button>("remove").clicked += RemoveSelected;
    }

    private void BindEffect(string button, TestEffect effect)
        => root.Q<Button>(button).clicked += () => Try(() =>
            bench.Apply(selectedId, effect, effect == TestEffect.Stun ? UnitTestBench.DefaultAmount(effect) : amountField.value));

    private void EditSelected() => ChangeLineup(() =>
    {
        TestUnitSpec edited = bench.FindSpec(selectedId).Clone();
        selectedOptions.Write(edited);
        bench.Edit(edited);
        if (bench.Phase != BattleManager.Phase.Preparation) ShowMessage("Charged and overrides apply after the next reset", false);
    });

    private void FocusSelected()
    {
        if (bench.TryGetUnit(selectedId, out TestUnit test) && test != null) testCamera.Focus(test.transform);
    }

    private void RemoveSelected()
    {
        if (selectedId >= 0) ChangeLineup(() => bench.Remove(selectedId));
    }

    // Refresh //

    private void Refresh()
    {
        if (!bench.Ready) return;

        bool preparing = bench.Phase == BattleManager.Phase.Preparation;
        startButton.text = preparing ? "Start" : "Reset";
        pauseButton.text = bench.Paused ? "Resume" : "Pause";
        status.text = preparing ? "Preparation" : $"{(bench.Winner.HasValue ? $"{bench.Winner} won" : "Battle")}  {bench.BattleTime:0.0}s";
        speedGroup.SetValueWithoutNotify(Array.IndexOf(Speeds, bench.Speed)); // the CLI can change it too

        lineupList.RefreshItems();
        RefreshDetails();
        RefreshMessage();
    }

    private void RefreshDetails()
    {
        bool shown = bench.TryGetUnit(selectedId, out TestUnit test);
        details.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
        if (!shown) return;

        UnitStats s = test.Unit.Stats;
        selectedName.text = $"#{selectedId}  {s.UnitData.unitName}  ({test.Unit.AI.CurrentState})";
        selectedStats.text =
            $"HP {s.CurrentHp:0} / {s.CurrentMaxHp:0}   Shield {s.CurrentShield:0}   MP {s.CurrentMp:0} / {s.CurrentMaxMp:0}\n" +
            $"ATT {s.CurrentAtt:0.#}   DEF {s.CurrentDef:0.#}   Atk speed {s.CurrentAttSpd:0.00}   Range {s.CurrentAttRange:0}\n" +
            $"Attack dmg {test.AttackDamage:0}   Skill dmg {test.SkillDamage:0}   Healed {test.Healed:0}   Shielded {test.Shielded:0}\n" +
            $"Skill: {(s.Skill != null ? s.Skill.name : "none")}";
    }

    // Messages //

    private void ShowMessage(string text, bool isError)
    {
        message.text = text;
        message.EnableInClassList("message--error", isError);
        messageUntil = Time.unscaledTime + MessageSeconds;
        RefreshMessage();
    }

    /// <summary>Short notices first, then the last logged error until the next reset.</summary>
    private void RefreshMessage()
    {
        bool notice = Time.unscaledTime < messageUntil;
        if (!notice && bench.Errors.Count > 0)
        {
            message.text = $"{bench.Errors.Count} errors in the console. Last: {bench.Errors[^1]}";
            message.EnableInClassList("message--error", true);
        }
        message.style.display = notice || bench.Errors.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
    }

    private bool Try(Action action)
    {
        try { action(); return true; }
        catch (InvalidOperationException e) { ShowMessage(e.Message, true); return false; }
    }

    private void ChangeLineup(Action change)
    {
        if (Try(change)) bench.SaveLineup();
    }

    // Board Input //

    private void Update()
    {
        if (!bench.Ready || Mouse.current == null) return;

        Mouse mouse = Mouse.current;
        bool overPanel = IsOverPanel(mouse.position.ReadValue());
        HandleCamera(mouse, overPanel);
        TileScript tile = HandlePointer(mouse, overPanel);
        if (Keyboard.current != null && !IsTyping()) HandleKeys(Keyboard.current);

        // Tile marks
        TileScript selectedTile = bench.TryGetUnit(selectedId, out TestUnit test) ? test.Unit.CurrentHexTile : null;
        Mark(ref hoverMark, draggedId >= 0 || BrushUnit != null ? tile : null, HoverColor);
        Mark(ref selectedMark, selectedTile != hoverMark ? selectedTile : null, SelectedColor);
    }

    private void HandleCamera(Mouse mouse, bool overPanel)
    {
        bool dragging = mouse.rightButton.isPressed || mouse.middleButton.isPressed;
        if (mouse.rightButton.wasPressedThisFrame || mouse.middleButton.wasPressedThisFrame) orbiting = !overPanel;
        if (!dragging) orbiting = false;
        if (orbiting || (!dragging && !overPanel)) testCamera.HandleMouse(mouse);
    }

    /// <summary>Place, select and drag. Returns the tile under the pointer.</summary>
    private TileScript HandlePointer(Mouse mouse, bool overPanel)
    {
        TileScript tile = null;
        UnitController unit = null;
        if (!overPanel && ClickResolver.TryResolve(cam, mouse.position.ReadValue(), out BaseTile hit, out unit)) tile = hit as TileScript;

        if (mouse.leftButton.wasPressedThisFrame && !overPanel)
        {
            root.focusController.focusedElement?.Blur(); // leave text fields
            if (unit != null && unit.TryGetComponent(out TestUnit test))
            {
                Select(test.Spec.id);
                if (bench.Phase == BattleManager.Phase.Preparation) draggedId = selectedId;
            }
            else if (tile != null && BrushUnit != null) Place(tile.GridCoordinate);
            else Select(-1);
        }
        else if (mouse.leftButton.wasReleasedThisFrame && draggedId >= 0)
        {
            int id = draggedId;
            draggedId = -1;
            if (tile != null && bench.FindSpec(id).Coord != tile.GridCoordinate) ChangeLineup(() => bench.Move(id, tile.GridCoordinate));
        }
        return tile;
    }

    private void HandleKeys(Keyboard keyboard)
    {
        if (keyboard.spaceKey.wasPressedThisFrame) StartOrReset();
        if (keyboard.rKey.wasPressedThisFrame) Restart();
        if (keyboard.pKey.wasPressedThisFrame) TogglePause();
        if (keyboard.fKey.wasPressedThisFrame) FocusSelected();
        if (keyboard.bKey.wasPressedThisFrame) testCamera.ShowBoard();
        if (keyboard.deleteKey.wasPressedThisFrame) RemoveSelected();
        if (keyboard.escapeKey.wasPressedThisFrame) { catalogList.ClearSelection(); Select(-1); }
    }

    private bool IsOverPanel(Vector2 mouse)
    {
        Vector2 point = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(mouse.x, Screen.height - mouse.y));
        return root.panel.Pick(point) != null;
    }

    private bool IsTyping()
        => root.focusController.focusedElement is VisualElement focused
        && (focused is TextField or FloatField || focused.GetFirstAncestorOfType<TextField>() != null || focused.GetFirstAncestorOfType<FloatField>() != null);

    private static void Mark(ref TileScript current, TileScript next, Color color)
    {
        if (current == next) return;
        if (current != null) current.Overlay.Hide();
        current = next;
        if (current == null) return;
        current.Overlay.Show();
        current.Overlay.SetColor(color);
    }

    // Shared Elements //

    /// <summary>List row with a main label and a dimmed one.</summary>
    private static VisualElement Row(string style)
    {
        var row = new VisualElement();
        row.AddToClassList(style);
        row.Add(new Label());
        var sub = new Label();
        sub.AddToClassList("sub");
        row.Add(sub);
        return row;
    }

    /// <summary>Passive / immortal / charged / overrides, used for new units and for the selected one.</summary>
    private class OptionFields
    {
        private readonly Toggle passive, immortal, charged;
        private readonly TextField overrides;

        public OptionFields(VisualElement parent, Action onChange)
        {
            var row = new VisualElement();
            row.AddToClassList("option-row");
            passive  = new Toggle { text = "Passive", tooltip = "AI off: stands still and takes hits" };
            immortal = new Toggle { text = "Immortal", tooltip = "Refills HP instead of dying" };
            charged  = new Toggle { text = "Charged", tooltip = "Starts with full MP, so it opens with its skill" };
            overrides = new TextField { isDelayed = true, tooltip = "UnitData fields for this unit only" };
            overrides.textEdition.placeholder = "maxHp=5000 critChance=0";
            row.Add(passive);
            row.Add(immortal);
            row.Add(charged);
            parent.Add(row);
            parent.Add(overrides);

            if (onChange == null) return;
            foreach (Toggle toggle in new[] { passive, immortal, charged }) toggle.RegisterValueChangedCallback(_ => onChange());
            overrides.RegisterValueChangedCallback(_ => onChange());
        }

        public void Read(TestUnitSpec spec)
        {
            passive.SetValueWithoutNotify(spec.passive);
            immortal.SetValueWithoutNotify(spec.immortal);
            charged.SetValueWithoutNotify(spec.charged);
            overrides.SetValueWithoutNotify(spec.overrides);
        }

        public void Write(TestUnitSpec spec)
        {
            spec.passive   = passive.value;
            spec.immortal  = immortal.value;
            spec.charged   = charged.value;
            spec.overrides = overrides.value;
        }
    }
}
