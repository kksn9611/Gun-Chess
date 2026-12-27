using UnityEngine;
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;

[RequireComponent(typeof(UnitController))]
public class UnitVisuals : MonoBehaviour
{
    private UnitController unit;
    [Header("Fire Point")]
    [SerializeField] private Transform firePoint;
    [SerializeField] private Transform hitBox;
    public Transform HitBox => hitBox;
    public Transform FirePoint => firePoint;

    [Header("Fire Effect")]
    [SerializeField] private float bulletReachTime = 0.15f;
    [SerializeField] private int burstCount = 3;
    [SerializeField] private float shotInterval = 0.05f;
    [Tooltip("Fire all pellets simultaneously (shotgun)")]
    [SerializeField] private bool burstAtOnce = false;
    [Tooltip("Random spread radius around hitbox (burstAtOnce only)")]
    [SerializeField] private float spreadRadius = 0.3f;
    [Tooltip("Bullet trail homes toward the target instead of flying to a fixed point")]
    [SerializeField] private bool homingTrail = false;

    [Header("Skill impact Effect")]
    [SerializeField] private GameObject impactEffectPrefab;

        [Header("Heal Effect")]
    [SerializeField] private GameObject healEffect;

    [Header("Shield Effect")]
    [SerializeField] private GameObject shieldEffect;
    [SerializeField] private Vector3 shieldScale = new Vector3 (0.55f, 0.55f, 0.55f);

    [Header("Sound Setting")]
    [SerializeField] private AudioClip attackSound;   // fired by PlaySound (Animation Event)
    [Range(0f, 1f)]
    [SerializeField] private float attackVolume = 1f;
    [SerializeField] private float attackPitch = 1f;
    [SerializeField] private float lowPassCutoff = 12000f; // low-pass applied to attack + skill sounds
    [SerializeField] private AudioClip skillSound;
    [Range(0f, 1f)]
    [SerializeField] private float skillSoundVolume = 1f;

    // Trail / VFX prefabs from UnitData
    private TrailRenderer bulletTrailPrefab;
    private GameObject skillProjectilePrefab;

    private CancellationTokenSource cts;
    private CancellationTokenSource healCts; // heal effect lifecycle
    private UniTaskCompletionSource fireSignal;
    private UniTaskCompletionSource skillSignal;

    private void Awake()
    {
        if (unit == null)
        { 
            unit = GetComponent<UnitController>();
        }
        if (healEffect != null)
        {
            healEffect = Instantiate(healEffect, this.transform);
            healEffect.SetActive(false);
        }
        if (shieldEffect != null)
        {
            shieldEffect = Instantiate(shieldEffect, this.transform);
            shieldEffect.transform.localScale = shieldScale;
            shieldEffect.SetActive(false);
        }
        cts = new CancellationTokenSource();
    }
    private void OnEnable()
    {
        unit.Stats.OnHealed += PlayHealEffect;
        unit.Stats.OnShieldChanged += UpdateShieldEffect;
    }

    private void OnDisable()
    {
        unit.Stats.OnHealed -= PlayHealEffect;
        unit.Stats.OnShieldChanged -= UpdateShieldEffect;
    }

    /// <summary>
    /// Initialize trail prefabs from UnitData and prewarm pools.
    /// Called by UnitController.Initialize().
    /// </summary>
    public void Initialize(UnitData data)
    {
        bulletTrailPrefab    = data.bulletTrailPrefab;
        skillProjectilePrefab = data.skillProjectilePrefab;

        if (bulletTrailPrefab != null && data.poolSize > 0)
            TrailPoolManager.Instance.Prewarm(bulletTrailPrefab, data.poolSize);
        if (skillProjectilePrefab != null && data.skillPoolSize > 0)
            VfxPoolManager.Instance.Prewarm(skillProjectilePrefab, data.skillPoolSize);
    }

    // Enemy Skin //

    private const string CamoPath = "Materials/Enemy/Agent_Camo";
    private const string BodyObject = "SK_Body";
    private const string LegsObject = "SK_Legs";
    private static Material enemyCamo; // shared, loaded once

    /// <summary>
    /// Re-skin an enemy-team unit's body and legs to Agent_Camo. Stages reuse player champion prefabs as
    /// enemies, so without this they wear their own faction camo and read as friendly units.
    /// </summary>
    public void ApplyEnemySkin()
    {
        if (enemyCamo == null) enemyCamo = Resources.Load<Material>(CamoPath);
        if (enemyCamo == null)
        {
            Debug.LogWarning($"[UnitVisuals] Enemy camo material not found at Resources/{CamoPath}");
            return;
        }

        foreach (SkinnedMeshRenderer r in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r.gameObject.name != BodyObject && r.gameObject.name != LegsObject) continue;

            // Slot 0 is the faction camo; slot 1 is the per-unit accent / belt, kept as-is so enemies
            // match how the dedicated Agent prefabs are built.
            Material[] mats = r.sharedMaterials;
            if (mats.Length == 0 || mats[0] == enemyCamo) continue;
            mats[0] = enemyCamo;
            r.sharedMaterials = mats; // instance-level assignment; the prefab asset is untouched
        }
    }
    private void OnDestroy()
    {
        cts?.Cancel();
        cts?.Dispose();
        CancelHealEffect();
    }

    /// <summary>Show the heal VFX for 1.5 seconds. Healing again restarts the timer.</summary>
    public void PlayHealEffect()
    {
        if(healEffect == null) return;

        CancelHealEffect();
        healCts = new CancellationTokenSource();
        healEffect.SetActive(true);
        HealEffectDisable(healCts.Token).Forget();
    }
    private async UniTaskVoid HealEffectDisable(CancellationToken ct)
    {
        await UniTask.Delay(1500, cancellationToken: ct);
        healEffect.SetActive(false);
    }
    private void CancelHealEffect()
    {
        healCts?.Cancel();
        healCts?.Dispose();
        healCts = null;
    }

    /// <summary>Show the shield VFX while a shield is active, hide it when depleted.</summary>
    private void UpdateShieldEffect(float currentShield, float maxHp)
    {
        if (shieldEffect != null) shieldEffect.SetActive(currentShield > 0f);
    }

    /// <summary>Play the skill SFX (2D). Volume mirrors the old PlayOneShot scaling: skillSoundVolume * attackVolume.</summary>
    public async UniTaskVoid PlaySkillSound(float delay)
    {
        if (delay > 0f)
        {
            await UniTask.WaitForSeconds(delay, cancellationToken: cts.Token);
        }
        if (skillSound == null || SoundManager.Instance == null) return;
        SoundManager.Instance.Play(new SfxParams
        {
            clip = skillSound, volume = skillSoundVolume * attackVolume, pitch = attackPitch,
            spatialBlend = 0f, category = SoundCategory.Sfx, lowPassCutoff = lowPassCutoff
        });
    }

    /// <summary>Play the attack SFX (2D). Called by Animation Event.</summary>
    public void PlaySound()
    {
        if (attackSound == null || SoundManager.Instance == null) return;
        SoundManager.Instance.Play(new SfxParams
        {
            clip = attackSound, volume = attackVolume, pitch = attackPitch,
            spatialBlend = 0f, category = SoundCategory.Sfx, lowPassCutoff = lowPassCutoff
        });
    }

    /// <summary>Called by Animation Event to trigger trail firing.</summary>
    public void OnFireEvent()
    {
        fireSignal?.TrySetResult();
    }
    public void OnSkillEvent()
    {
        skillSignal?.TrySetResult();
    }

    public UniTask WaitForSkillEvent(CancellationToken ct)
    {
        skillSignal = new UniTaskCompletionSource();
        return skillSignal.Task.AttachExternalCancellation(ct);
    }


    /// <summary>Skill projectile prefab assigned from UnitData.</summary>
    public GameObject SkillProjectilePrefab => skillProjectilePrefab;

    /// <summary>
    /// Get a trail from the centralized pool, positioned at fire point.
    /// </summary>
    public TrailRenderer GetTrail(TrailRenderer prefab)
    {
        return TrailPoolManager.Instance.Get(prefab, firePoint.position);
    }

    /// <summary>
    /// Get a skill projectile from the pool, positioned at fire point.
    /// </summary>
    public GameObject GetSkillProjectile()
    {
        if (skillProjectilePrefab == null) return null;
        return VfxPoolManager.Instance.Get(skillProjectilePrefab, firePoint.position, Quaternion.identity);
    }

    // Fire Effect //
    public void FireWeaponEffect(UnitController target, Action onLastHit)
    {
        if (target == null || bulletTrailPrefab == null)
        {
            onLastHit?.Invoke();
            return;
        }

        BurstAsync(target, onLastHit).Forget();
    }
    private async UniTaskVoid BurstAsync(UnitController target, Action onLastHit)
    {
        fireSignal?.TrySetResult(); // previous attack got no event (very high attack speed): fire it now

        // Wait for Animation Event (OnFireEvent)
        fireSignal = new UniTaskCompletionSource();
        await fireSignal.Task.AttachExternalCancellation(cts.Token);

        if (target == null || target.Stats.CurrentHp <= 0) return;

        if (burstAtOnce)
        {
            // Shotgun: fire all pellets simultaneously with spread
            Vector3 center = target.Visuals.HitBox.position;

            for (int i = 0; i < burstCount; i++)
            {
                Vector3 offset = UnityEngine.Random.insideUnitSphere * spreadRadius;
                offset.y = 0f;
                Vector3 hitPoint = center + offset;

                TrailRenderer trail = GetTrail(bulletTrailPrefab);
                bool isLastShot = (i == burstCount - 1);
                Action shotCb = isLastShot ? onLastHit : null;
                Action<TrailRenderer> ret = (t) => TrailPoolManager.Instance.Return(bulletTrailPrefab, t);
                if (homingTrail)
                    SpawnTrailHomingAsync(trail, target.Visuals.HitBox, bulletReachTime, shotCb, ret).Forget();
                else
                    SpawnTrailAsync(trail, hitPoint, bulletReachTime, shotCb, ret).Forget();
            }
        }
        else
        {
            // Sequential burst fire
            for (int i = 0; i < burstCount; i++)
            {
                if (target == null || target.Stats.CurrentHp <= 0) return;

                Vector3 finalHitPoint = target.Visuals.HitBox.position;
                TrailRenderer trail = GetTrail(bulletTrailPrefab);

                bool isLastShot = (i == burstCount - 1);
                Action shotCb = isLastShot ? onLastHit : null;
                Action<TrailRenderer> ret = (t) => TrailPoolManager.Instance.Return(bulletTrailPrefab, t);
                if (homingTrail)
                    SpawnTrailHomingAsync(trail, target.Visuals.HitBox, bulletReachTime, shotCb, ret).Forget();
                else
                    SpawnTrailAsync(trail, finalHitPoint, bulletReachTime, shotCb, ret).Forget();

                if (!isLastShot)
                    await UniTask.WaitForSeconds(shotInterval, cancellationToken: cts.Token);
            }
        }
    }

    public void SpawnProjectile(TrailRenderer trail, Vector3 hitPoint, float reachTime, Action onHit, Action<TrailRenderer> returnToPool)
    {
        if (trail == null) return;
        SpawnTrailAsync(trail, hitPoint, reachTime, onHit, returnToPool).Forget();
    }

    public void SpawnProjectile(TrailRenderer trail, Transform target, float reachTime, Action onHit, Action<TrailRenderer> returnToPool)
    {
        if (trail == null) return;
        SpawnTrailHomingAsync(trail, target, reachTime, onHit, returnToPool).Forget();
    }

    /// <summary>Spawn a pooled GameObject projectile that homes toward target.</summary>
    public void SpawnProjectile(GameObject projectile, GameObject prefabKey, Transform target, float reachTime, Action onHit)
    {
        if (projectile == null) return;
        SpawnProjectileHomingAsync(projectile, prefabKey, target, reachTime, onHit).Forget();
    }

    private async UniTaskVoid SpawnProjectileHomingAsync(GameObject projectile, GameObject prefabKey, Transform target, float reachTime, Action onHit)
    {
        try
        {
            if (reachTime <= 0f) reachTime = 0.01f;
            Vector3 initialTarget = (target != null) ? target.position : projectile.transform.position;
            float speed = Vector3.Distance(projectile.transform.position, initialTarget) / reachTime;
            float elapsed = 0f;

            while (elapsed < reachTime)
            {
                if (projectile == null) return;
                Vector3 targetPos = (target != null) ? target.position : projectile.transform.position;
                if (projectile.transform.position != targetPos)
                {
                    projectile.transform.LookAt(targetPos);
                }
                projectile.transform.position = Vector3.MoveTowards(projectile.transform.position, targetPos, speed * Time.deltaTime);
                elapsed += Time.deltaTime;
                await UniTask.Yield(cts.Token);
            }

            if (target != null && projectile != null)
            {
                projectile.transform.position = target.position;
                if (impactEffectPrefab != null)
                {
                    // simple impact effect play
                    Instantiate(impactEffectPrefab, target.position, projectile.transform.rotation);
                }
                onHit?.Invoke();
            }
        }
        finally
        {
            if (projectile != null)
                VfxPoolManager.Instance.Return(prefabKey, projectile);
        }
    }

    private async UniTaskVoid SpawnTrailAsync(TrailRenderer trail, Vector3 hitPoint, float reachTime, Action onHit, Action<TrailRenderer> returnToPool)
    {
        Vector3 startPosition = trail.transform.position;

        if (reachTime <= 0f) reachTime = 0.01f;
        try
        {
            await trail.transform.DOMove(hitPoint, reachTime).SetEase(Ease.Linear).ToUniTask(cancellationToken: cts.Token);
            onHit?.Invoke();

            // wait for trail to fade before returning to pool
            await UniTask.Delay(System.TimeSpan.FromSeconds(trail.time), cancellationToken: cts.Token);
        }
        finally
        {
            returnToPool?.Invoke(trail);
        }
    }

    // Homing Trail //
    private async UniTaskVoid SpawnTrailHomingAsync(TrailRenderer trail, Transform target, float reachTime, Action onHit, Action<TrailRenderer> returnToPool)
    {
        Vector3 startPos = trail.transform.position;
        try
        {
            if (reachTime <= 0f) reachTime = 0.01f;

            // Calculate constant speed from initial distance
            Vector3 initialTarget = (target != null) ? target.position : startPos;
            float speed = Vector3.Distance(startPos, initialTarget) / reachTime;
            float elapsed = 0f;

            while (elapsed < reachTime)
            {
                Vector3 targetPos = (target != null) ? target.position : trail.transform.position;
                trail.transform.position = Vector3.MoveTowards(trail.transform.position, targetPos, speed * Time.deltaTime);
                elapsed += Time.deltaTime;
                await UniTask.Yield(cts.Token);
            }

            if (target != null)
            {
                trail.transform.position = target.position;
                onHit?.Invoke();
            }

            await UniTask.Delay(System.TimeSpan.FromSeconds(trail.time), cancellationToken: cts.Token);
        }
        finally
        {
            returnToPool?.Invoke(trail);
        }
    }
}
