using System;
using UnityEngine;
using UnityEngine.InputSystem;

public class BarManager : MonoBehaviour
{
    [SerializeField] private UnitBar barPrefab;
    [SerializeField] private Transform canvasTransform;
    [SerializeField] private Key toggleStarsKey = Key.Tab;

    // Star Display //

    /// <summary>Player's choice to see the stars of own units. On the field they still hide during battle.</summary>
    public static bool StarsOn { get; private set; } = true;
    public static event Action OnStarsToggled;

    /// <summary>Switch the stars on or off. Also usable as a UI button target.</summary>
    public void ToggleStars()
    {
        StarsOn = !StarsOn;
        OnStarsToggled?.Invoke();
    }

    private void Update()
    {
        if (toggleStarsKey != Key.None && Keyboard.current != null && Keyboard.current[toggleStarsKey].wasPressedThisFrame)
            ToggleStars();
    }

    // Bars //

    /// <summary>Create the overhead bar when a unit spawns.</summary>
    private void CreateBar(UnitController target)
    {
        if (barPrefab == null) return;
        Instantiate(barPrefab, canvasTransform).Initialize(target, target.uiAnchor);
    }

    private void OnEnable()
    {
        UnitController.OnUnitSpawned += CreateBar;
    }

    private void OnDisable()
    {
        UnitController.OnUnitSpawned -= CreateBar;
    }
}
