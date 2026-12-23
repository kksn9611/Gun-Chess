using System;
using System.Globalization;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// One unit of the test lineup. Plain data shared by the panel, the CLI and the saved lineup file.
/// </summary>
[Serializable]
public class TestUnitSpec
{
    public int id;                    // assigned by UnitTestBench
    public string unit;               // UnitData asset name (e.g. Chaos_1_Star1)
    public Team team = Team.Player;
    public int x = -1;                // tile coordinate; negative = first free tile of the team's side
    public int y = -1;
    public bool passive;              // AI off: stands still and takes hits
    public bool immortal;             // refills HP instead of dying
    public bool charged;              // starts with full MP, so the first action is the skill
    public string overrides = "";     // UnitData fields for this unit only (e.g. "maxHp=5000 critChance=0")

    public Vector2Int Coord
    {
        get => new Vector2Int(x, y);
        set { x = value.x; y = value.y; }
    }

    public TestUnitSpec Clone() => (TestUnitSpec)MemberwiseClone();

    // Overrides //

    /// <summary>Return the asset itself, or a runtime copy with the overrides applied. The asset is never changed.</summary>
    public UnitData BuildData(UnitData source)
    {
        if (string.IsNullOrWhiteSpace(overrides)) return source;

        UnitData copy = Object.Instantiate(source);
        copy.name = source.name;
        foreach (string pair in overrides.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = pair.Split('=');
            FieldInfo field = typeof(UnitData).GetField(parts[0], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            bool numeric = field != null && (field.FieldType == typeof(float) || field.FieldType == typeof(int));
            if (!numeric || parts.Length != 2 || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
                throw new InvalidOperationException($"Bad override '{pair}'. Use numeric UnitData fields, e.g. maxHp=5000 critChance=0");

            field.SetValue(copy, field.FieldType == typeof(int) ? (object)Mathf.RoundToInt(value) : value);
        }
        return copy;
    }
}
