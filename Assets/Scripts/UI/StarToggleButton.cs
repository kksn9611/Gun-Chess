using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Star button above the shop: click switches the stars of own units.
/// The state lives in BarManager, so the button also follows the key.
/// </summary>
public class StarToggleButton : MonoBehaviour
{
    [SerializeField] private BarManager barManager;
    [SerializeField] private Button button;
    [SerializeField] private Graphic background; // only this darkens, the star stays bright
    [SerializeField] private Color backgroundOn = Color.white;
    [SerializeField] private Color backgroundOff = new Color32(0x24, 0x40, 0x5F, 0xFF);

    private void OnEnable()
    {
        button.onClick.AddListener(barManager.ToggleStars);
        BarManager.OnStarsToggled += Refresh;
        Refresh();
    }

    private void OnDisable()
    {
        button.onClick.RemoveListener(barManager.ToggleStars);
        BarManager.OnStarsToggled -= Refresh;
    }

    /// <summary>Match the background to the current state.</summary>
    private void Refresh() => background.color = BarManager.StarsOn ? backgroundOn : backgroundOff;
}
