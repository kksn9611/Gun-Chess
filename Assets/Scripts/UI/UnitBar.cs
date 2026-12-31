using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Overhead bar of one unit: HP (shield, damage trail, ticks) with MP below it and the star level above.
/// Created by BarManager on unit spawn, follows the unit's uiAnchor.
/// </summary>
public class UnitBar : MonoBehaviour
{
    [SerializeField] private GameObject barRoot; // HP + MP, hidden on the bench

    [Header("HP")]
    [SerializeField] private Image fill;       // current HP, tinted by team
    [SerializeField] private Image shieldFill; // shield, drawn under fill so it continues where the HP ends
    [SerializeField] private Image trailFill;  // HP and shield lost a moment ago, drawn under both
    [SerializeField] private RawImage tickImage;
    [SerializeField] private float hpPerTick = 250f;

    [Header("MP")]
    [SerializeField] private GameObject mpRoot; // hidden for units without a skill
    [SerializeField] private Image mpFill;

    [Header("Star Level")]
    [SerializeField] private GameObject starRoot; // own units, on the field in the Preparation phase only
    [SerializeField] private RectTransform[] stars; // one per level
    [SerializeField] private float starSpacing = 22f;

    [Header("Team Color")]
    [SerializeField] private Color allyColor = new Color32(0xB9, 0xF2, 0x08, 0xFF);
    [SerializeField] private Color enemyColor = new Color32(0xFF, 0x33, 0x22, 0xFF);

    [Header("Damage Trail")]
    [SerializeField] private float trailDelay = 0.3f; // seconds the lost part stays before it shrinks
    [SerializeField] private float trailSpeed = 0.7f; // bar lengths per second

    private UnitController targetUnit;
    private Transform targetAnchor;
    private Camera mainCam;

    private float barMax = 1f; // HP amount of the full bar length
    private float barEnd;      // current HP + shield
    private float trailEnd;    // where the trail ends, >= barEnd
    private float trailStart;  // time the trail starts to shrink

    // Screen-to-canvas conversion (works for Overlay and Camera/World Space canvases alike) //
    private RectTransform canvasRect;
    private Camera uiCamera; // null for Screen Space - Overlay, the canvas's render camera otherwise

    public void Initialize(UnitController target, Transform uiAnchor)
    {
        targetUnit = target;
        targetUnit.Stats.OnHpChanged += OnHpChanged;
        targetUnit.Stats.OnShieldChanged += OnShieldChanged;
        targetUnit.Stats.OnMpChanged += UpdateMp;
        targetUnit.OnBenchState += BarStateChanged;
        targetUnit.OnDestroyed += DestroyBar;
        BattleManager.OnBattleStart += RefreshStars;
        BattleManager.OnPreparationStart += RefreshStars;
        BarManager.OnStarsToggled += RefreshStars;
        mainCam = Camera.main;
        targetAnchor = uiAnchor;

        canvasRect = transform.parent as RectTransform; // bar is instantiated directly under the canvas
        Canvas canvas = canvasRect != null ? canvasRect.GetComponent<Canvas>() : null;
        uiCamera = (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay) ? canvas.worldCamera : null;

        fill.color = targetUnit.CurrentTeam == Team.Player ? allyColor : enemyColor;
        mpRoot.SetActive(targetUnit.Stats.Skill != null);

        RefreshHp();
        SnapTrail();
        UpdateMp(targetUnit.Stats.CurrentMp, targetUnit.Stats.CurrentMaxMp);

        SetStars(targetUnit.Stats.StarLevel);
        RefreshStars();

        barRoot.SetActive(!targetUnit.IsOnBench);
    }

    // Visibility //

    /// <summary>Bench ↔ field transition, also a dead unit's return to the field. The bench shows only the stars.</summary>
    private void BarStateChanged(bool isOnBench)
    {
        gameObject.SetActive(true);
        barRoot.SetActive(!isOnBench);
        RefreshStars();
        SnapTrail(); // damage from before the bar was hidden is old news
    }

    /// <summary>LateUpdate can't clean up a hidden bar (dead unit), so the unit's own destruction does.</summary>
    private void DestroyBar()
    {
        if (this != null) Destroy(gameObject);
    }

    // HP / Shield //

    private void OnHpChanged(float currentHp, float maxHp)
    {
        RefreshHp();
        if (currentHp <= 0f) gameObject.SetActive(false); // hide immediately on death
    }

    private void OnShieldChanged(float currentShield, float maxHp) => RefreshHp();

    /// <summary>HP and shield share the bar. If they exceed max HP, the whole bar is scaled down to fit both.</summary>
    private void RefreshHp()
    {
        UnitStats stats = targetUnit.Stats;
        float newEnd = stats.CurrentHp + stats.CurrentShield;

        if (newEnd < barEnd && trailEnd <= barEnd) trailStart = Time.time + trailDelay; // first hit of a new trail
        barEnd   = newEnd;
        barMax   = Mathf.Max(stats.CurrentMaxHp, barEnd, 1f);
        trailEnd = Mathf.Max(trailEnd, barEnd);

        fill.fillAmount       = stats.CurrentHp / barMax;
        shieldFill.fillAmount = stats.CurrentShield > 0f ? barEnd / barMax : 0f;
        trailFill.fillAmount  = trailEnd / barMax;
        tickImage.uvRect      = new Rect(0, 0, barMax / hpPerTick, 1);
    }

    // Damage Trail //

    private void SnapTrail()
    {
        trailEnd = barEnd;
        trailFill.fillAmount = trailEnd / barMax;
    }

    private void UpdateTrail()
    {
        if (trailEnd <= barEnd || Time.time < trailStart) return;
        trailEnd = Mathf.MoveTowards(trailEnd, barEnd, trailSpeed * barMax * Time.deltaTime);
        trailFill.fillAmount = trailEnd / barMax;
    }

    // Star Level //

    /// <summary>Own units only, they help building the deck. The field hides them outside the Preparation phase, the bench keeps them.</summary>
    private void RefreshStars()
    {
        bool preparing = BattleManager.Instance.CurrentPhase == BattleManager.Phase.Preparation;
        bool own = targetUnit.CurrentTeam == Team.Player;
        starRoot.SetActive(BarManager.StarsOn && own && (preparing || targetUnit.IsOnBench));
    }

    /// <summary>Show one star per level, centered above the bar.</summary>
    private void SetStars(int level)
    {
        int count = Mathf.Min(level, stars.Length);
        for (int i = 0; i < stars.Length; i++)
        {
            stars[i].gameObject.SetActive(i < count);
            stars[i].anchoredPosition = new Vector2((i - (count - 1) / 2f) * starSpacing, 0f);
        }
    }

    // MP //

    private void UpdateMp(float currentMp, float maxMp)
    {
        mpFill.fillAmount = maxMp > 0f ? currentMp / maxMp : 0f;
    }

    private void LateUpdate()
    {
        if (targetUnit == null) return; // destroyed this frame, DestroyBar is already on its way

        if (!targetUnit.gameObject.activeInHierarchy)
        {
            gameObject.SetActive(false);
            return;
        }

        UpdateTrail();

        // Convert to canvas-local space instead of assigning world position directly: only equivalent to
        // screen pixels under Screen Space - Overlay, and silently wrong (bar flies off to whatever world
        // point those pixel numbers name) under Screen Space - Camera / World Space.
        Vector2 screenPoint = mainCam.WorldToScreenPoint(targetAnchor.position);
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, screenPoint, uiCamera, out Vector2 localPoint))
            transform.localPosition = localPoint;
    }

    private void OnDestroy()
    {
        BattleManager.OnBattleStart -= RefreshStars;
        BattleManager.OnPreparationStart -= RefreshStars;
        BarManager.OnStarsToggled -= RefreshStars;
        if (targetUnit != null)
        {
            targetUnit.Stats.OnHpChanged -= OnHpChanged;
            targetUnit.Stats.OnShieldChanged -= OnShieldChanged;
            targetUnit.Stats.OnMpChanged -= UpdateMp;
            targetUnit.OnBenchState -= BarStateChanged;
            targetUnit.OnDestroyed -= DestroyBar;
        }
    }
}
