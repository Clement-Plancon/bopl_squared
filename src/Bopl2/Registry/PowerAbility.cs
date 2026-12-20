using System;
using Bopl2.Bridge;
using Bopl2.Sim;
using BoplFixedMath;
using UnityEngine;

namespace Bopl2.Registry
{
    /// <summary>
    /// Base class of every Bopl² power, as seen by the game.
    ///
    /// The game instantiates one copy of the template per slime and per slot, and calls
    /// <see cref="EnterAbility"/> when the ability button is pressed and the slot is off cooldown. Bopl² powers
    /// are all "instant" abilities: the slime keeps its body; the power only issues a <see cref="CastCommand"/>
    /// to the deterministic simulation (<see cref="SimHost"/>), which owns all gameplay state. This component
    /// therefore holds no gameplay state except a stable caster key, which makes clones, revives, dropped
    /// pickups and round restarts safe by construction.
    /// </summary>
    public abstract class PowerAbility : AbilityMonoBehaviour, IPlayerIdHolder
    {
        [NonSerialized] public PlayerInfo info;
        [NonSerialized] private bool ignoreNextCooldown;
        [NonSerialized] private FixTransform fixTrans;
        [NonSerialized] private int casterKey = -1;

        /// <summary>The power implemented by the simulation core.</summary>
        protected abstract PowerKind Kind { get; }

        protected virtual void Awake()
        {
            Updater.RegisterUpdatable(this);
            fixTrans = GetComponent<FixTransform>();
        }

        // ---- AbilityMonoBehaviour contract (all members overridden: valid whether virtual or abstract) ----
        public override bool IsRope => false;
        public override bool CooldownStoppedDuringTimeStop => false;
        public override bool IgnoreNextCooldown
        {
            get { bool v = ignoreNextCooldown; return v; }
        }
        public override void Init() { }
        public override bool IsEnabled() => true;
        public override void UpdateSim(Fix simDeltaTime) { }
        public override void UpdateCooldowns(PlayerBody playerBody) { }
        public override PlayerCollision GetPlayerCollision() => null;
        public override SlimeController GetSlimeController() => info.slimeController;
        public override bool IsInstant() => true;
        public override bool IsCastable(Player player) => true;
        public override Fix GetCooldown() => SimHost.CooldownFor(Kind, casterKey).ToFix();

        public override void EnterAbility(PlayerInfo playerInfo, Action<AbilityExitInfo> onExitAbility)
        {
            info = playerInfo;
            gameObject.SetActive(true);
            if (fixTrans != null) fixTrans.position = playerInfo.position;
            try
            {
                if (casterKey < 0) casterKey = SimHost.NewCasterKey();
                var cmd = BuildCommand(playerInfo);
                var result = SimHost.Cast(cmd);
                ignoreNextCooldown = result == CastResult.NoCooldown;
            }
            catch (Exception e)
            {
                ignoreNextCooldown = false;
                Plugin.Log.LogError($"Bopl² {GetType().Name} cast failed: {e}");
            }
            gameObject.SetActive(false);
        }

        public override void ExitAbility(AbilityExitInfo exitInfo) { gameObject.SetActive(false); }

        // ---- IPlayerIdHolder ----
        // The game's IPlayerIdHolder has three members. All of them must be implemented: if one is missing, Mono
        // refuses to load the type and AddComponent fails ("script could not be instantiated"), for all five
        // powers at once. GetPlayerMaterial is the one 1.0.1 lacked; every published ability mod returns
        // the player's material here.
        public int GetPlayerId() => info.playerId;
        public void SetPlayerId(int id) { info.playerId = id; }
        public Material GetPlayerMaterial() => info.playerMaterial;

        private CastCommand BuildCommand(PlayerInfo pi)
        {
            var slime = pi.slimeController;
            FV2 pos = pi.position.ToFV2();
            if (slime != null && !slime.IsDestroyed && slime.body != null) pos = slime.body.position.ToFV2();
            var player = GameBridge.PlayerById(pi.playerId);
            FV2 aim = player != null ? player.AimVector().ToFV2() : FV2.Zero;
            bool facingRight = slime != null ? slime.isFacingRight() : pi.isFacingRight;
            if (aim.SqrLength < F.Milli(10)) aim = facingRight ? FV2.Right : FV2.Left;
            return new CastCommand
            {
                Kind = Kind,
                CasterKey = casterKey,
                PlayerId = pi.playerId,
                Team = player != null ? player.Team : pi.playerId,
                Slot = pi.AbilityButtonUsedIndex012,
                SlimeHandle = slime != null ? slime.HierarchyNumber : -1,
                Position = pos,
                Aim = aim.NormalizedOr(FV2.Right),
                Scale = player != null ? player.Scale.ToF() : F.One,
                Grounded = pi.isGrounded,
            };
        }
    }
}
