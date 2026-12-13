using SMSModForge.Shared;
using UnityEngine;

namespace SMSModForge.PackPlugin
{
    /// <summary>
    /// What a scene does as it appears, played (2026-12-08): the plan <see cref="SceneShow.For"/> made from its
    /// Sound and Effect. One of the game's signals is raised as the game raises it; otherwise its sound, its effect
    /// and the skip check are each done here, the way the signals' own triggers do them (measured in the game).
    /// </summary>
    internal static class SceneShowing
    {
        private const string Tag = "[SMSModForge.PackPlugin] ";

        public static void Play(SceneShow.Plan plan, PackContext ctx, string who)
        {
            if (plan == null || plan.Keep || ctx == null) return;
            if (plan.Signal != null)
            {
                ActionRuntime.EmitSignal(plan.Signal, ctx);
                return;
            }

            // A signal's sound on its own: what its trigger plays, on the game's sound-effect channel.
            if (plan.SoundOf == SceneShow.Kiss)
            {
                var names = SceneShow.KissClips;
                PlayGames(names[Random.Range(0, names.Length)], SceneShow.KissVolume, ctx, who);
            }
            else if (plan.SoundOf == SceneShow.Flash)
                PlayGames(SceneShow.CameraClip, SceneShow.CameraVolume, ctx, who);

            if (plan.Clip != null) ActionRuntime.PlaySound(plan.Clip, null, 0f, ctx, who);

            if (plan.Effect != null && !EffectRuntime.PlayTemplateOrKey(ctx, plan.Effect))
                ctx.Log?.LogWarning(Tag + who + ": effect '" + plan.Effect + "' did not play.");

            if (plan.SkipCheck)
            {
                var check = TransformExtensions.ResolveGameObject(SceneShow.SkipCheckPath);
                if (check != null) check.SetActive(true);
                else ctx.Log?.LogWarning(Tag + who + ": the game has no '" + SceneShow.SkipCheckPath + "' (a game update?).");
            }
        }

        private static void PlayGames(string name, float volume, PackContext ctx, string who)
        {
            var clip = UiAssets.Sound(name);
            if (clip != null) GameAudio.PlaySfx(clip, volume);
            else ctx.Log?.LogWarning(Tag + who + ": the game has no sound '" + name + "' (a game update?).");
        }
    }
}
