using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Added to units spawned by UnitTestBench. Applies passive / immortal and records combat numbers.
/// </summary>
[DefaultExecutionOrder(100)] // after UnitCCHandler.Update, which restarts the AI when a stun ends
public class TestUnit : MonoBehaviour
{
    public TestUnitSpec Spec { get; private set; }
    public UnitController Unit { get; private set; }

    // Recorded since battle start. Damage is after defense and capped at the HP + shield that was left //

    public int Attacks { get; private set; }
    public int Casts { get; private set; }
    public float AttackDamage { get; private set; }
    public float SkillDamage { get; private set; }
    public float DamageTaken { get; private set; }
    public float Healed { get; private set; }
    public float Shielded { get; private set; }
    public float DeathTime { get; private set; } = -1f; // battle time; negative = alive

    public float DamageDealt => AttackDamage + SkillDamage;
    public bool IsDead => Unit.AI.CurrentState == UnitState.Dead;

    private readonly List<(float raw, float dealt)> unclaimedHits = new(); // hits of this frame, waiting for the attacker's event
    private int hitFrame;
    private TileScript holdTile; // where a unit that must not act stays
    private float lastHp;
    private float lastShield;
    private bool refilling; // immortal refill is not a heal

    /// <summary>Attach to a freshly spawned unit.</summary>
    public void Init(TestUnitSpec spec)
    {
        Spec = spec;
        Unit = GetComponent<UnitController>();
        holdTile = TileManager.Instance.GetTile(spec.Coord);
        lastHp = Unit.Stats.CurrentHp;

        Unit.OnBeforeAttack     += (_, _) => { if (!Spec.passive) Attacks++; };
        Unit.OnBeforeSkillCast  += () => { if (!Spec.passive) Casts++; };
        Unit.OnAttackHit        += (_, target, damage) => AttackDamage += ClaimHit(target, damage);
        Unit.OnSkillHit         += (_, target, damage) => SkillDamage += ClaimHit(target, damage);
        Unit.OnBeforeTakeDamage += (_, damage) => OnHit(damage);
        Unit.Stats.OnHpChanged     += OnHpChanged;
        Unit.Stats.OnShieldChanged += OnShieldChanged;
        Unit.AI.OnStateChanged     += OnStateChanged;

        if (spec.charged) Unit.Stats.SetMp(Unit.Stats.CurrentMaxMp);
        Unit.AI.enabled = !spec.passive; // a disabled UnitAI does not hear OnBattleStart
        HoldStill();
    }

    /// <summary>Reset the numbers. Called at battle start.</summary>
    public void BeginRecording()
    {
        Attacks = Casts = 0;
        AttackDamage = SkillDamage = DamageTaken = Healed = Shielded = 0f;
        DeathTime = -1f;
    }

    // Passive //

    /// <summary>Spec.passive was changed during a battle: stop or go on from the current tile.</summary>
    public void RefreshPassive()
    {
        Unit.AI.enabled = !Spec.passive;
        holdTile = Unit.CurrentHexTile;
        HoldStill();
    }

    private void Update() => HoldStill();

    /// <summary>Undo any action of a unit that must not act: passive ones always, everyone before the battle.</summary>
    private void HoldStill()
    {
        if (!Spec.passive && BattleManager.Instance.CurrentPhase != BattleManager.Phase.Preparation) return;

        UnitState state = Unit.AI.CurrentState;
        if (state != UnitState.Moving && state != UnitState.Attacking && state != UnitState.Casting) return;

        Unit.Animator.ResetTriggers(); // before the Animator runs, so no fire event follows
        Unit.Movement.StopMovement();
        if (Unit.CurrentHexTile != holdTile) Unit.PlaceOnTile(holdTile); // the AI already claimed the next tile
        else Unit.AI.ResetState();
    }

    // Damage //

    private void OnHit(float raw)
    {
        UnitStats stats = Unit.Stats;
        float damage = raw * (1f - stats.CurrentDef / 100f);
        if (Spec.immortal) Refill(damage);

        float dealt = Mathf.Min(damage, stats.CurrentHp + stats.CurrentShield);
        DamageTaken += dealt;

        if (hitFrame != Time.frameCount) unclaimedHits.Clear();
        hitFrame = Time.frameCount;
        unclaimedHits.Add((raw, dealt));
    }

    /// <summary>Damage the target really took from this hit; 0 when it was already dead.</summary>
    private static float ClaimHit(UnitController target, float raw)
    {
        if (!target.TryGetComponent(out TestUnit hit) || hit.hitFrame != Time.frameCount) return 0f;

        int index = hit.unclaimedHits.FindIndex(h => h.raw == raw);
        if (index < 0) return 0f;
        float dealt = hit.unclaimedHits[index].dealt;
        hit.unclaimedHits.RemoveAt(index);
        return dealt;
    }

    /// <summary>Refill before a lethal hit; grow max HP if a single hit is larger than the whole bar.</summary>
    private void Refill(float damage)
    {
        UnitStats stats = Unit.Stats;
        if (damage - stats.CurrentShield < stats.CurrentHp) return;

        refilling = true;
        if (damage >= stats.CurrentMaxHp)
            stats.ApplyStatModifier(StatType.MaxHp, damage * 2f / stats.UnitData.maxHp * 100f);
        stats.SetHp(stats.CurrentMaxHp);
        refilling = false;
    }

    // Stat Events //

    private void OnHpChanged(float hp, float maxHp)
    {
        if (hp > lastHp && !refilling) Healed += hp - lastHp;
        lastHp = hp;
    }

    private void OnShieldChanged(float shield, float maxHp)
    {
        if (shield > lastShield) Shielded += shield - lastShield;
        lastShield = shield;
    }

    private void OnStateChanged(UnitState state)
    {
        if (state == UnitState.Dead) DeathTime = UnitTestBench.Instance.BattleTime;
    }
}
