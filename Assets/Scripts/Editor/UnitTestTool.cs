using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityCliConnector;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// "unity-cli unit_test": drives the UnitTest scene from the command line. Guide: Docs/UnitTest.md
/// </summary>
[UnityCliTool(Name = "unit_test", Description =
    "Unit test scene. Actions: open, units, run, report, start, reset, lineup, add, edit, move, remove, effect, speed, pause, screenshot. Guide: Docs/UnitTest.md")]
public static class UnitTestTool
{
    private const string ScenePath = "Assets/Scenes/UnitTest.unity";
    private const string DefaultShotPath = "Temp/UnitTest/shot.png";
    private const float DefaultSeconds = 30f;
    private const double MaxWaitSeconds = 100; // unity-cli gives up after 120

    public class Parameters
    {
        [ToolParameter("open | units | run | report | start | reset | lineup | add | edit | move | remove | effect | speed | pause | screenshot", Required = true)]
        public string Action { get; set; }

        [ToolParameter("run, lineup: units to place, [{unit, team, x, y, passive, immortal, charged, overrides}]. Only unit is required", Required = false)]
        public string Lineup { get; set; }

        [ToolParameter("run: stop and pause after this many battle seconds", Required = false, DefaultValue = "30")]
        public float Seconds { get; set; }

        [ToolParameter("run, speed: time scale 0.05 - 10", Required = false)]
        public float Speed { get; set; }

        [ToolParameter("run: random seed. Reduces variance, does not make runs identical", Required = false)]
        public int Seed { get; set; }

        [ToolParameter("units: text to search for in asset, display and skill names", Required = false)]
        public string Filter { get; set; }

        [ToolParameter("add: UnitData asset name, or a unique part of it", Required = false)]
        public string Unit { get; set; }

        [ToolParameter("add: Player | Enemy", Required = false, DefaultValue = "Player")]
        public string Team { get; set; }

        [ToolParameter("add, move: tile column 0 - 6. add picks a free tile when omitted", Required = false)]
        public int X { get; set; }

        [ToolParameter("add, move: tile row 0 - 7 (0 - 3 player side, 4 - 7 enemy side)", Required = false)]
        public int Y { get; set; }

        [ToolParameter("add, edit: AI off, stands still and takes hits", Required = false)]
        public bool Passive { get; set; }

        [ToolParameter("add, edit: refills HP instead of dying", Required = false)]
        public bool Immortal { get; set; }

        [ToolParameter("add, edit: starts with full MP", Required = false)]
        public bool Charged { get; set; }

        [ToolParameter("add, edit: UnitData fields for this unit only, e.g. \"maxHp=5000 critChance=0\"", Required = false)]
        public string Overrides { get; set; }

        [ToolParameter("edit, move, remove, effect, screenshot (close-up): unit id from the report", Required = false)]
        public int Id { get; set; }

        [ToolParameter("effect: damage | heal | shield | stun | mp | kill", Required = false)]
        public string Effect { get; set; }

        [ToolParameter("effect: HP amount, or seconds for stun", Required = false, DefaultValue = "100 (stun: 2)")]
        public float Amount { get; set; }

        [ToolParameter("pause: true | false", Required = false, DefaultValue = "true")]
        public bool Paused { get; set; }

        [ToolParameter("Any report, units: JSON instead of a table", Required = false, DefaultValue = "false")]
        public bool Json { get; set; }

        [ToolParameter("screenshot: output PNG", Required = false, DefaultValue = DefaultShotPath)]
        public string Path { get; set; }

        [ToolParameter("screenshot with id: camera angle, 0 = front, 180 = back", Required = false, DefaultValue = "0")]
        public float Angle { get; set; }
    }

    // Menu //

    [MenuItem("Tools/Unit Test/Open and Play")]
    private static void OpenFromMenu()
    {
        if (EditorApplication.isPlaying || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        OpenAndPlay();
    }

    private static void OpenAndPlay()
    {
        EditorSceneManager.OpenScene(ScenePath);
        EditorApplication.isPlaying = true;
    }

    // Command //

    public static async Task<object> HandleCommand(JObject args)
    {
        try
        {
            RejectUnknownArguments(args);
            string action = ((string)args["action"] ?? "").ToLowerInvariant();
            if (action == "open") return Open();
            asJson = (bool?)args["json"] ?? false;

            UnitTestBench bench = await WaitForBench();
            return action switch
            {
                "units"      => Units(bench, (string)args["filter"]),
                "run"        => await Run(bench, args),
                "report"     => Report(bench),
                "start"      => Do(bench, bench.StartBattle),
                "reset"      => Do(bench, bench.ResetBoard),
                "lineup"     => Do(bench, () => bench.SetLineup(ParseLineup(args["lineup"]))),
                "add"        => Do(bench, () => bench.Add(ParseSpec(args))),
                "edit"       => Do(bench, () => bench.Edit(EditedSpec(bench, args))),
                "move"       => Do(bench, () => bench.Move(Require<int>(args, "id"), new Vector2Int(Require<int>(args, "x"), Require<int>(args, "y")))),
                "remove"     => Do(bench, () => bench.Remove(Require<int>(args, "id"))),
                "effect"     => Do(bench, () => ApplyEffect(bench, args)),
                "speed"      => Do(bench, () => bench.Speed = Require<float>(args, "speed")),
                "pause"      => Do(bench, () => bench.Paused = (bool?)args["paused"] ?? true),
                "screenshot" => Screenshot(bench, args),
                _            => new ErrorResponse($"Unknown action '{action}'. See: unity-cli list")
            };
        }
        catch (Exception e) when (e is InvalidOperationException or JsonException or FormatException or ArgumentException)
        {
            return new ErrorResponse(e.Message); // bad request, not a failure of the tool
        }
    }

    private static object Do(UnitTestBench bench, Action change)
    {
        change();
        return Report(bench);
    }

    private static object Open()
    {
        if (EditorApplication.isPlaying)
            return UnitTestBench.Instance != null
                ? new SuccessResponse("Already open")
                : new ErrorResponse("Another scene is playing. Stop it first: unity-cli editor stop");

        for (int i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty)
                return new ErrorResponse($"Scene '{SceneManager.GetSceneAt(i).name}' has unsaved changes. Save or discard them first");

        OpenAndPlay();
        // The connector drops requests during the domain reload, so the caller has to retry
        return new SuccessResponse("Opening. Repeat action=report until it prints 'Preparation' (about 5 seconds)");
    }

    private static async Task<UnitTestBench> WaitForBench()
    {
        if (!EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("The unit test scene is not running. Use action=open first");

        double deadline = EditorApplication.timeSinceStartup + 20;
        while (UnitTestBench.Instance == null || !UnitTestBench.Instance.Ready)
        {
            if (EditorApplication.timeSinceStartup > deadline)
                throw new InvalidOperationException("No UnitTestBench found. Is another scene playing?");
            await Task.Yield();
        }
        return UnitTestBench.Instance;
    }

    // Run //

    /// <summary>Fight the lineup from a clean board and return the report when it ends or the time is up.</summary>
    private static async Task<object> Run(UnitTestBench bench, JObject args)
    {
        float seconds = (float?)args["seconds"] ?? DefaultSeconds;
        if (args["seed"] != null) UnityEngine.Random.InitState((int)args["seed"]);
        if (args["speed"] != null) bench.Speed = (float)args["speed"];
        if (args["lineup"] != null) bench.SetLineup(ParseLineup(args["lineup"]));
        else bench.ResetBoard();
        bench.StopTime = seconds;
        bench.StartBattle();

        double deadline = EditorApplication.timeSinceStartup + MaxWaitSeconds;
        while (bench != null && bench.Phase == BattleManager.Phase.Battle && !bench.Paused)
        {
            if (EditorApplication.timeSinceStartup > deadline)
                return Report(bench, "Still running. Poll with action=report, or use a higher speed");
            await Task.Yield();
        }
        if (bench == null) return new ErrorResponse("Play mode was stopped during the run");
        return Report(bench, bench.Winner.HasValue ? $"{bench.Winner} won" : $"Paused at {bench.BattleTime:0.0}s without a winner");
    }

    // Output //

    private static bool asJson; // commands run one at a time

    private static object Units(UnitTestBench bench, string filter)
    {
        var found = bench.Search(filter).Select(d => new
        {
            unit = d.name, name = d.unitName, star = d.starLevel, d.cost, d.maxHp, d.maxMp, d.att, d.def, range = d.attRange, d.attSpd,
            skill = d.skill != null ? d.skill.name : "-", type = d.skill != null ? d.skill.GetType().Name : "-"
        }).ToList();
        return Answer($"{found.Count} units", asJson ? found : Table(found));
    }

    private static object Report(UnitTestBench bench, string title = null)
    {
        title ??= bench.Paused ? $"{bench.Phase} (paused)" : bench.Phase.ToString();
        string summary = $"{title}   time {Round(bench.BattleTime)}s   speed {bench.Speed}   errors {bench.Errors.Count}";
        var units = bench.Lineup.Select(spec => UnitReport(bench, spec)).ToList();

        if (asJson) return Answer(summary, new
        {
            summary, phase = bench.Phase.ToString(), winner = bench.Winner?.ToString(),
            time = Round(bench.BattleTime), paused = bench.Paused, speed = bench.Speed, units, errors = bench.Errors
        });
        return Answer(summary, string.Join("\n", new[] { summary, Table(units) }.Concat(bench.Errors.Select(error => $"ERROR {error}"))));
    }

    /// <summary>unity-cli prints only data when there is any.</summary>
    private static object Answer(string message, object data) => new SuccessResponse(message, data);

    private static object UnitReport(UnitTestBench bench, TestUnitSpec spec)
    {
        if (!bench.TryGetUnit(spec.id, out TestUnit test))
            throw new InvalidOperationException($"Unit {spec.id} ({spec.unit}) could not be spawned, see the console");

        UnitStats stats = test.Unit.Stats;
        UnitController target = test.IsDead ? null : test.Unit.AI.CurrentTarget;
        float time = test.IsDead ? test.DeathTime : bench.BattleTime;
        return new
        {
            spec.id, spec.unit, team = spec.team.ToString(),
            state  = test.Unit.AI.CurrentState.ToString(),
            tile   = $"{test.Unit.CurrentCoord.x},{test.Unit.CurrentCoord.y}",
            target = target != null && target.TryGetComponent(out TestUnit other) ? other.Spec.id : (int?)null,
            hp     = Round(stats.CurrentHp), maxHp = Round(stats.CurrentMaxHp), shield = Round(stats.CurrentShield),
            mp     = Round(stats.CurrentMp), maxMp = Round(stats.CurrentMaxMp),
            att    = Round(stats.CurrentAtt), def = Round(stats.CurrentDef), attSpd = Round(stats.CurrentAttSpd),
            attacks = test.Attacks, casts = test.Casts,
            attackDmg = Round(test.AttackDamage), skillDmg = Round(test.SkillDamage),
            dps    = time > 0f ? Round(test.DamageDealt / time) : 0f,
            taken  = Round(test.DamageTaken), healed = Round(test.Healed), shielded = Round(test.Shielded),
            diedAt = test.IsDead ? Round(test.DeathTime) : (float?)null,
            options = Options(spec)
        };
    }

    /// <summary>Aligned text table, one column per property.</summary>
    private static string Table<T>(IReadOnlyList<T> rows)
    {
        if (rows.Count == 0) return "(none)";
        List<JObject> objects = rows.Select(row => JObject.FromObject(row)).ToList();
        List<string[]> lines = objects.Select(o => o.Properties().Select(p => Cell(p.Value)).ToArray()).ToList();
        lines.Insert(0, objects[0].Properties().Select(p => p.Name).ToArray());

        int[] widths = Enumerable.Range(0, lines[0].Length).Select(i => lines.Max(line => line[i].Length)).ToArray();
        return string.Join("\n", lines.Select(line => string.Join("  ", line.Select((cell, i) => cell.PadRight(widths[i]))).TrimEnd()));

        static string Cell(JToken value) => value.Type == JTokenType.Null || (string)value == "" ? "-" : (string)value;
    }

    private static string Options(TestUnitSpec spec)
        => string.Join(" ", new[] { spec.passive ? "passive" : null, spec.immortal ? "immortal" : null, spec.charged ? "charged" : null, spec.overrides }
            .Where(s => !string.IsNullOrEmpty(s)));

    private static float Round(float value) => (float)Math.Round(value, 2);

    private static object Screenshot(UnitTestBench bench, JObject args)
    {
        Transform closeUp = null;
        if (args["id"] != null)
        {
            int id = (int)args["id"];
            bench.FindSpec(id);
            if (!bench.TryGetUnit(id, out TestUnit test) || test == null) throw new InvalidOperationException($"Unit {id} is gone");
            closeUp = test.transform;
        }

        string path = Path.GetFullPath((string)args["path"] ?? DefaultShotPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var camera = UnityEngine.Object.FindFirstObjectByType<UnitTestCamera>();
        File.WriteAllBytes(path, camera.Capture(closeUp, (float?)args["angle"] ?? 0f));
        return new SuccessResponse("Saved", new { path });
    }

    // Input //

    private static readonly JsonSerializer Strict = JsonSerializer.Create(new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error });

    /// <summary>A typo such as "immortl" must not silently give a wrong test.</summary>
    private static void RejectUnknownArguments(JObject args)
    {
        var known = typeof(Parameters).GetProperties().Select(p => p.Name.ToLowerInvariant()).ToHashSet();
        List<string> unknown = args.Properties().Select(p => p.Name).Where(name => !known.Contains(name)).ToList();
        if (unknown.Count > 0) throw new InvalidOperationException($"Unknown parameter: {string.Join(", ", unknown)}. Known: {string.Join(", ", known)}");
    }

    private static T Require<T>(JObject args, string name)
        => args[name] != null ? args[name].ToObject<T>() : throw new InvalidOperationException($"'{name}' is required");

    private static List<TestUnitSpec> ParseLineup(JToken token)
    {
        if (token is JValue { Type: JTokenType.String } text) token = JToken.Parse((string)text);
        return token is JArray array
            ? array.Select(item => item.ToObject<TestUnitSpec>(Strict)).ToList()
            : throw new InvalidOperationException("'lineup' must be an array, e.g. [{\"unit\":\"Chaos_1_Star1\"},{\"unit\":\"Agent_1\",\"team\":\"Enemy\"}]");
    }

    private static TestUnitSpec ParseSpec(JObject args) => args.ToObject<TestUnitSpec>();

    /// <summary>Current options of the unit with the given arguments on top.</summary>
    private static TestUnitSpec EditedSpec(UnitTestBench bench, JObject args)
    {
        TestUnitSpec spec = bench.FindSpec(Require<int>(args, "id")).Clone();
        spec.passive   = (bool?)args["passive"] ?? spec.passive;
        spec.immortal  = (bool?)args["immortal"] ?? spec.immortal;
        spec.charged   = (bool?)args["charged"] ?? spec.charged;
        spec.overrides = (string)args["overrides"] ?? spec.overrides;
        return spec;
    }

    private static void ApplyEffect(UnitTestBench bench, JObject args)
    {
        TestEffect effect = Require<TestEffect>(args, "effect");
        bench.Apply(Require<int>(args, "id"), effect, (float?)args["amount"] ?? UnitTestBench.DefaultAmount(effect));
    }
}
