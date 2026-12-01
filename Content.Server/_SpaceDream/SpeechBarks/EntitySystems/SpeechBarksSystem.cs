using Content.Shared._SpaceDream.SpeechBarks;
using Content.Shared._SpaceDream.SpeechBarks.Components;
using Content.Shared._SpaceDream.SpeechBarks.Events;
using Content.Shared._SpaceDream.SpeechBarks.Prototypes;
using Content.Shared.Chat;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._SpaceDream.SpeechBarks.EntitySystems;

public sealed partial class SpeechBarksSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private MobThresholdSystem _mobThreshold = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>Audible range of a spoken bark, in tiles.</summary>
    public const float SpeechRange = 15f;

    /// <summary>Audible range of a whispered bark, in tiles.</summary>
    public const float WhisperRange = 6f;

    /// <summary>Extra tiles so listeners walking into range don't miss the start of a phrase.</summary>
    private const float AudienceMargin = 2f;

    private readonly Dictionary<EntityUid, TimeSpan> _nextAllowedBark = new();
    private bool _enabled;
    private int _maxBarksPerPhrase;
    private TimeSpan _minInterval;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<EntitySpokeEvent>(OnEntitySpoke);
        SubscribeLocalEvent<SpeechBarksComponent, ComponentShutdown>(OnSpeechBarksShutdown);

        _cfg.OnValueChanged(SpeechBarkCCVars.Enabled, value => _enabled = value, true);
        _cfg.OnValueChanged(SpeechBarkCCVars.MaxBarksPerPhrase, value => _maxBarksPerPhrase = Math.Max(0, value), true);
        _cfg.OnValueChanged(SpeechBarkCCVars.MinInterval, value => _minInterval = TimeSpan.FromSeconds(Math.Clamp(value, 0f, 5f)), true);
    }

    private void OnEntitySpoke(EntitySpokeEvent args)
    {
        if (!_enabled || args.Channel != null)
            return;

        if (!TryComp<SpeechBarksComponent>(args.Source, out var comp) ||
            comp.BarkPrototype == null ||
            !_proto.TryIndex(comp.BarkPrototype.Value, out var bark))
        {
            return;
        }

        var text = args.ObfuscatedMessage ?? args.Message;
        if (string.IsNullOrWhiteSpace(text))
            return;

        var condition = GetCondition(args.Source);
        if (condition.Silent)
            return;

        if (_nextAllowedBark.TryGetValue(args.Source, out var nextAllowed) && _timing.CurTime < nextAllowed)
            return;

        var segments = SpeechBarkProsody.BuildPlaybackSegments(text, bark, _maxBarksPerPhrase, condition);
        if (segments.Length == 0)
            return;

        _nextAllowedBark[args.Source] = _timing.CurTime + _minInterval;

        var isWhisper = args.ObfuscatedMessage != null;
        var range = isWhisper ? WhisperRange : SpeechRange;
        var ev = new PlaySpeechBarksEvent(
            GetNetEntity(args.Source),
            bark.Sound,
            segments,
            isWhisper,
            range);

        RaiseNetworkEvent(ev, GetAudience(args.Source, range));
    }

    /// <summary>
    /// Players who can hear a bark of <paramref name="source"/> at <paramref name="range"/>.
    /// <c>Filter.Pvs</c> would reach everyone in twice the PVS range (~50 tiles) while barks are heard at 15 at most.
    /// </summary>
    public Filter GetAudience(EntityUid source, float range)
    {
        return Filter.Empty().AddInRange(
            _transform.GetMapCoordinates(source),
            range + AudienceMargin,
            entMan: EntityManager);
    }

    private void OnSpeechBarksShutdown(Entity<SpeechBarksComponent> ent, ref ComponentShutdown args)
    {
        _nextAllowedBark.Remove(ent.Owner);
    }

    private SpeechBarkCondition GetCondition(EntityUid source)
    {
        if (TryComp<MobStateComponent>(source, out var mobState))
        {
            if (mobState.CurrentState == MobState.Dead)
                return SpeechBarkCondition.SilentCondition;

            if (mobState.CurrentState == MobState.Critical)
                return SpeechBarkCondition.CriticalCondition;
        }

        var severity = 0f;
        if (TryComp<DamageableComponent>(source, out var damageable))
        {
#pragma warning disable CS0618 // We only use this as a soft audio expression modifier.
            var totalDamage = _damage.GetTotalDamage((source, damageable));
#pragma warning restore CS0618

            if (_mobThreshold.TryGetIncapPercentage(source, totalDamage, out var percentage))
                severity = Math.Clamp(percentage.Value.Float(), 0f, 1f);
        }

        return severity switch
        {
            >= 0.75f => SpeechBarkCondition.HeavyDamageCondition,
            >= 0.35f => SpeechBarkCondition.LightDamageCondition,
            _ => SpeechBarkCondition.HealthyCondition,
        };
    }
}
