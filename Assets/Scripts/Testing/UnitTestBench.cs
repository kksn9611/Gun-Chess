using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>Direct actions on a live unit.</summary>
public enum TestEffect { Damage, Heal, Shield, Stun, Mp, Kill }

/// <summary>
/// Core of the UnitTest scene: owns the lineup and drives the battle.
/// UnitTestPanel (mouse) and UnitTestTool (unity-cli) are both thin front-ends of this class.
/// </summary>
/// <remarks>Requests that make no sense throw InvalidOperationException with a message for the user.</remarks>
public class UnitTestBench : MonoBehaviour
{
    public static UnitTestBench Instance { get; private set; }

    [SerializeField] private UnitSpawner unitSpawner;
    [SerializeField] private SynergyManager synergyManager;
    [SerializeField] private Transform barsRoot;                // parent of the HP/MP bars
    [Tooltip("Used until a lineup has been saved from the panel")]
    [SerializeField] private List<TestUnitSpec> defaultLineup;

    private const string SavePath = "UserSettings/UnitTestLineup.json"; // per user, ignored by git
    private const int MaxErrors = 20;

    private readonly List<TestUnitSpec> lineup = new();
    private readonly Dictionary<int, TestUnit> units = new();   // lineup id -> spawned unit
    private readonly List<string> errors = new();
    private List<UnitData> catalog;
    private TileScript boardTile;                               // destroyed when the grid is rebuilt
    private int nextId = 1;
    private float speed = 1f;
    private bool paused;
    private bool prevRunInBackground;

    /// <summary>Fired after units were added, removed, moved, edited or respawned.</summary>
    public event Action OnLineupChanged;

    public bool Ready { get; private set; }
    public IReadOnlyList<TestUnitSpec> Lineup => lineup;
    public IReadOnlyList<UnitData> Catalog => catalog;
    /// <summary>Errors and exceptions logged since the last reset.</summary>
    public IReadOnlyList<string> Errors => errors;
    public BattleManager.Phase Phase => BattleManager.Instance.CurrentPhase;
    public float BattleTime { get; private set; }
    /// <summary>Pause the running battle at this battle time. 0 = never; cleared on reset.</summary>
    public float StopTime { get; set; }
    public Team? Winner { get; private set; }

    public float Speed
    {
        get => speed;
        set { speed = Mathf.Clamp(value, 0.05f, 10f); ApplyTimeScale(); }
    }

    public bool Paused
    {
        get => paused;
        set { paused = value; ApplyTimeScale(); }
    }

    private void ApplyTimeScale() => Time.timeScale = paused ? 0f : speed;

    // Lifecycle //

    private void Awake()
    {
        Instance = this;
        catalog = LoadCatalog();
        prevRunInBackground = Application.runInBackground;
        Application.runInBackground = true; // the CLI drives the scene while the editor is unfocused
    }

    private void OnEnable()
    {
        BattleManager.OnBattleEnd += OnBattleEnd;
        Application.logMessageReceived += OnLog;
    }

    private void OnDisable()
    {
        BattleManager.OnBattleEnd -= OnBattleEnd;
        Application.logMessageReceived -= OnLog;
    }

    private void OnDestroy()
    {
        Time.timeScale = 1f;
        Application.runInBackground = prevRunInBackground;
        if (Instance == this) Instance = null;
    }

    private IEnumerator Start()
    {
        yield return new WaitForSecondsRealtime(0.5f); // HexGridLayout creates the tiles (same wait as RoundManager)

        SetLineup(File.Exists(SavePath) ? JsonUtility.FromJson<SavedLineup>(File.ReadAllText(SavePath)).units : defaultLineup, true);
        Ready = true;
    }

    private void Update()
    {
        if (!Ready) return;
        if (Phase == BattleManager.Phase.Battle)
        {
            BattleTime += Time.deltaTime;
            if (StopTime > 0f && BattleTime >= StopTime) { StopTime = 0f; Paused = true; }
        }
        if (boardTile == null) ResetBoard(); // grid was rebuilt (HexGridLayout.OnValidate): units stand on dead tiles
    }

    private void OnBattleEnd(Team winner) => Winner = winner;

    private void OnLog(string message, string stackTrace, LogType type)
    {
        if (type == LogType.Log || type == LogType.Warning || errors.Count >= MaxErrors) return;
        string source = stackTrace.Split('\n').FirstOrDefault(line => line.Contains("Assets/")); // first project line
        errors.Add(source == null ? message : $"{message} | {source.Trim()}");
    }

    // Catalog //

    /// <summary>Every UnitData in the project, so new units show up without registration.</summary>
    private static List<UnitData> LoadCatalog()
    {
#if UNITY_EDITOR
        return UnityEditor.AssetDatabase.FindAssets("t:UnitData")
            .Select(guid => UnityEditor.AssetDatabase.LoadAssetAtPath<UnitData>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid)))
            .OrderBy(data => data.name, StringComparer.Ordinal)
            .ToList();
#else
        return new List<UnitData>();
#endif
    }

    /// <summary>Find by asset name, or by a part of the asset / display name if only one unit matches.</summary>
    public UnitData FindUnit(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) throw new InvalidOperationException("No unit name given");

        UnitData exact = catalog.Find(data => data.name.Equals(query, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;

        List<UnitData> matches = Search(query).ToList();
        if (matches.Count == 1) return matches[0];
        throw new InvalidOperationException(matches.Count == 0
            ? $"Unit '{query}' not found"
            : $"'{query}' matches {matches.Count} units: {string.Join(", ", matches.Take(12).Select(data => data.name))}");
    }

    /// <summary>Units whose asset, display or skill name contains the text.</summary>
    public IEnumerable<UnitData> Search(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return catalog;
        return catalog.Where(data => Contains(data.name) || Contains(data.unitName) || (data.skill != null && Contains(data.skill.name)));

        bool Contains(string s) => s != null && s.IndexOf(text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // Lineup //

    /// <summary>Replace the whole lineup. All-or-nothing unless skipInvalid (used for saved files).</summary>
    public void SetLineup(IEnumerable<TestUnitSpec> specs, bool skipInvalid = false)
    {
        var next = new List<TestUnitSpec>();
        foreach (TestUnitSpec spec in specs)
        {
            try { next.Add(Validate(spec, next, false)); }
            catch (InvalidOperationException e) when (skipInvalid) { Debug.LogWarning($"[UnitTestBench] Skipped: {e.Message}"); }
        }

        for (int i = 0; i < next.Count; i++) next[i].id = i + 1; // id = position in the given list
        nextId = next.Count + 1;
        foreach (int id in units.Keys.ToList()) Despawn(id);     // before their ids are reused
        lineup.Clear();
        lineup.AddRange(next);
        ResetBoard();
    }

    /// <summary>Add a unit and spawn it. Also works during a battle.</summary>
    public TestUnitSpec Add(TestUnitSpec spec)
    {
        TestUnitSpec added = Validate(spec, lineup, true);
        if (TileManager.Instance.GetTile(added.Coord).IsOccupied)
            throw new InvalidOperationException($"Tile ({added.x},{added.y}) is occupied right now");

        added.id = nextId++;
        lineup.Add(added);
        Spawn(added);
        WakeIdleUnits();
        OnLineupChanged?.Invoke();
        return added;
    }

    public void Remove(int id)
    {
        lineup.Remove(FindSpec(id));
        Despawn(id);
        if (Phase == BattleManager.Phase.Preparation) synergyManager.Recalculate();
        UnitManager.Instance.CheckBattleEnd();
        OnLineupChanged?.Invoke();
    }

    /// <summary>Change a unit's start tile. Swaps when another unit starts there.</summary>
    public void Move(int id, Vector2Int coord)
    {
        TestUnitSpec spec = FindSpec(id);
        if (Phase != BattleManager.Phase.Preparation) throw new InvalidOperationException("Reset before moving units");
        if (TileManager.Instance.GetTile(coord) == null) throw new InvalidOperationException($"No tile at ({coord.x},{coord.y})");
        if (spec.Coord == coord) return;

        TestUnitSpec other = lineup.Find(s => s.Coord == coord);
        if (other != null) other.Coord = spec.Coord;
        spec.Coord = coord;
        Respawn(spec, other);
    }

    /// <summary>Change a unit's options. Before a battle it respawns; otherwise overrides wait for the next reset.</summary>
    public void Edit(TestUnitSpec edited)
    {
        TestUnitSpec spec = FindSpec(edited.id);
        edited.BuildData(FindUnit(edited.unit)); // throws on bad overrides

        spec.passive   = edited.passive;
        spec.immortal  = edited.immortal;
        spec.charged   = edited.charged;
        spec.overrides = edited.overrides;

        if (Phase == BattleManager.Phase.Preparation) { Respawn(spec); return; }
        if (units.TryGetValue(spec.id, out TestUnit unit) && !unit.IsDead) unit.RefreshPassive();
        WakeIdleUnits();
        OnLineupChanged?.Invoke();
    }

    public TestUnitSpec FindSpec(int id)
        => lineup.Find(spec => spec.id == id) ?? throw new InvalidOperationException($"No unit with id {id}");

    /// <summary>Spawned unit of a lineup id. The object may be destroyed after death; its numbers stay readable.</summary>
    public bool TryGetUnit(int id, out TestUnit unit) => units.TryGetValue(id, out unit);

    /// <summary>
    /// Check a spec against the units already in place and return a completed copy (without id).
    /// avoidLiveUnits: also skip tiles that units moved to during the battle.
    /// </summary>
    private TestUnitSpec Validate(TestUnitSpec source, List<TestUnitSpec> others, bool avoidLiveUnits)
    {
        UnitData data = FindUnit(source.unit);
        TestUnitSpec spec = source.Clone();
        spec.unit = data.name;
        if (spec.team == Team.Neutral) throw new InvalidOperationException("Team must be Player or Enemy");
        spec.BuildData(data); // throws on bad overrides

        if (spec.x < 0 || spec.y < 0) spec.Coord = FindFreeTile(spec.team, others, avoidLiveUnits);
        if (TileManager.Instance.GetTile(spec.Coord) == null)
            throw new InvalidOperationException($"No tile at ({spec.x},{spec.y})");
        if (others.Exists(other => other.Coord == spec.Coord))
            throw new InvalidOperationException($"Tile ({spec.x},{spec.y}) is already used");
        return spec;
    }

    /// <summary>First free tile from the front line backwards, center column first.</summary>
    private static Vector2Int FindFreeTile(Team team, List<TestUnitSpec> others, bool avoidLiveUnits)
    {
        List<TileScript> tiles = TileManager.Instance.AllTiles.ToList();
        int center = tiles.Max(tile => tile.GridCoordinate.x) / 2;
        int playerFront = tiles.Max(tile => tile.GridCoordinate.y) / 2; // rows 0..3 player, 4..7 enemy

        TileScript free = tiles
            .Where(tile => tile.GridCoordinate.y <= playerFront == (team == Team.Player))
            .Where(tile => !(avoidLiveUnits && tile.IsOccupied) && !others.Exists(other => other.Coord == tile.GridCoordinate))
            .OrderBy(tile => Mathf.Abs(tile.GridCoordinate.y - playerFront))
            .ThenBy(tile => Mathf.Abs(tile.GridCoordinate.x - center))
            .FirstOrDefault();
        return free != null ? free.GridCoordinate : throw new InvalidOperationException($"No free tile left for {team}");
    }

    // Battle //

    /// <summary>Start the battle, resetting first if one was already fought.</summary>
    public void StartBattle()
    {
        if (Phase == BattleManager.Phase.Battle) throw new InvalidOperationException("Battle is already running");
        if (!lineup.Exists(spec => spec.team == Team.Player) || !lineup.Exists(spec => spec.team == Team.Enemy))
            throw new InvalidOperationException("Place at least one Player and one Enemy unit");

        if (Phase == BattleManager.Phase.Result) ResetBoard();
        Paused = false;
        foreach (TestUnit unit in units.Values) unit.BeginRecording();
        BattleManager.Instance.StartBattle();
    }

    /// <summary>Respawn the lineup at its start tiles and return to Preparation.</summary>
    public void ResetBoard()
    {
        if (Phase == BattleManager.Phase.Battle) BattleManager.Instance.EndBattle(Team.Neutral); // lets ground zones and skill VFX clean up

        foreach (int id in units.Keys.ToList()) Despawn(id);
        foreach (Transform bar in barsRoot) Destroy(bar.gameObject); // bars of dead units never remove themselves
        UnitManager.Instance.ClearAll();
        TileManager.Instance.ClearAllOccupied();

        BattleManager.Instance.ResetBattle();
        BattleTime = 0f;
        StopTime = 0f;
        Winner = null;
        errors.Clear();
        Paused = false;

        boardTile = TileManager.Instance.AllTiles.First();
        foreach (TestUnitSpec spec in lineup) Spawn(spec);
        synergyManager.Recalculate();
        OnLineupChanged?.Invoke();
    }

    public static float DefaultAmount(TestEffect effect) => effect == TestEffect.Stun ? 2f : 100f;

    /// <summary>Act on a live unit. Amount: HP for damage/heal/shield, seconds for stun.</summary>
    public void Apply(int id, TestEffect effect, float amount)
    {
        FindSpec(id);
        if (!units.TryGetValue(id, out TestUnit test) || test.IsDead) throw new InvalidOperationException($"Unit {id} is dead");

        UnitController unit = test.Unit;
        switch (effect)
        {
            case TestEffect.Damage: unit.TakeDamage(amount); break;
            case TestEffect.Heal:   unit.Stats.ApplyHeal(amount); break;
            case TestEffect.Shield: unit.Stats.ApplyShield(amount); break;
            case TestEffect.Stun:   unit.CCHandler.ApplyStun(amount); break;
            case TestEffect.Mp:     unit.Stats.SetMp(unit.Stats.CurrentMaxMp); break;
            case TestEffect.Kill:   unit.Stats.SetHp(0f); unit.Die(); break;
        }
    }

    // Spawn //

    private void Spawn(TestUnitSpec spec)
    {
        TileScript tile = TileManager.Instance.GetTile(spec.Coord);
        UnitController unit = unitSpawner.SpawnUnit(spec.BuildData(FindUnit(spec.unit)), tile, spec.team);
        if (unit == null) return; // UnitSpawner logged the reason

        TestUnit test = unit.gameObject.AddComponent<TestUnit>();
        test.Init(spec);
        units[spec.id] = test;
    }

    private void Despawn(int id)
    {
        if (!units.Remove(id, out TestUnit test) || test == null) return; // already destroyed after death

        UnitController unit = test.Unit;
        unit.AI.enabled = false; // Destroy waits for the end of the frame; don't hear a battle started before that
        unit.ClearSkillVfx();
        if (unit.CurrentTile != null) unit.CurrentTile.IsOccupied = false;
        UnitManager.Instance.RemoveUnit(unit, unit.CurrentTeam);
        Destroy(unit.gameObject);
    }

    private void Respawn(params TestUnitSpec[] specs)
    {
        foreach (TestUnitSpec spec in specs) if (spec != null) Despawn(spec.id); // free all tiles first
        foreach (TestUnitSpec spec in specs) if (spec != null) Spawn(spec);
        synergyManager.Recalculate();
        OnLineupChanged?.Invoke();
    }

    /// <summary>UnitAI does not search again once it found no target, so units added mid-battle must wake the others.</summary>
    private void WakeIdleUnits()
    {
        if (Phase != BattleManager.Phase.Battle) return;
        foreach (TestUnit test in units.Values)
            if (test != null && !test.Spec.passive && test.Unit.AI.CurrentState == UnitState.Idle)
                test.Unit.AI.EnterIdleState();
    }

    // Save //

    [Serializable]
    private class SavedLineup { public List<TestUnitSpec> units; }

    /// <summary>Remember the lineup for the next play session. Only the panel saves, so CLI runs don't replace it.</summary>
    public void SaveLineup() => File.WriteAllText(SavePath, JsonUtility.ToJson(new SavedLineup { units = lineup }, true));
}
