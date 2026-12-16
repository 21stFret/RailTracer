using System.Collections.Generic;
using UnityEngine;
using Step = RailTracer.Tutorial.GuideStep;

namespace RailTracer
{
    // The tutorial's guided opening (20.13): in Third class, the first time, walk to the window by the door, end the
    // turn, window hop to the marked window, stealth-kill the guard beside it (Train.GuideWindow / GuideHop /
    // GuideVictim). The step comes from the car's state each frame (so undo and restarts just work); each step's card
    // shows once, its hint stays on the banner, the target tile glows, and other clicks on the floor are ignored.
    // Over once the kill lands, or if anyone notices you or you're hurt (then it's free play).
    public partial class Game
    {
        readonly HashSet<Step> guideCarded = new HashSet<Step>();
        GameObject guideGlow;

        Enemy GuideVictim => c != null && c.enemies.Count > Train.GuideVictim ? c.enemies[Train.GuideVictim] : null;

        Step? GuideNow()
        {
            if (walking || endless || carIndex != 0 || phase != Phase.Play || !tut.WantsGuide) return null;
            var v = GuideVictim;
            if (v == null) return null; // the start screen's empty backdrop
            if (v.state == EnemyState.Dead || c.Over || c.hp < startHp || c.enemies.Exists(e => e.awareness != Awareness.Unaware))
            {
                if (!busy) tut.GuideDone(); // the kill landed, or the plan fell apart: the rest is yours
                return null;
            }
            if (c.player == Train.GuideHop) return v.InPlay && c.CantAct(Act.QuietKill, v) == null ? Step.Kill : (Step?)null;
            if (c.player == Train.GuideWindow) return c.CanHopTo(Train.GuideHop) ? Step.Hop : Step.EndTurn;
            return Step.Walk;
        }

        // Each frame of play: the step's card the first time it comes up (after the walkthrough), and the glowing tile.
        void GuideFrame()
        {
            var step = GuideNow();
            if (step.HasValue && walkQueued && !busy && playerRoute.Count == 0 && !tut.Active && guideCarded.Add(step.Value))
                tut.QueueGuide(step.Value, GuideTargets(step.Value));
            Cell? tile = step == Step.Walk ? Train.GuideWindow : step == Step.Hop ? Train.GuideHop : step == Step.Kill ? GuideVictim.pos : (Cell?)null;
            if (tile == null || busy) { if (guideGlow) guideGlow.SetActive(false); return; }
            if (!guideGlow)
            {
                guideGlow = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(guideGlow.GetComponent<Collider>());
                guideGlow.name = "Guide Tile";
                guideGlow.transform.SetParent(root, false); // goes with the car
                guideGlow.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                guideGlow.transform.localScale = Vector3.one * 0.9f;
                guideGlow.GetComponent<Renderer>().sharedMaterial = Transparent(Fill(Bone, 0.5f));
            }
            guideGlow.SetActive(true);
            guideGlow.transform.localPosition = World(tile.Value) + Vector3.up * 0.035f;
            guideGlow.GetComponent<Renderer>().sharedMaterial.color = Fill(Bone, 0.35f + 0.25f * Mathf.Sin(Time.unscaledTime * 3f));
        }

        System.Func<IList<Rect>> GuideTargets(Step step)
        {
            switch (step)
            {
                case Step.Walk: return () => new[] { TileRect(Train.GuideWindow) };
                case Step.Hop: return () => new[] { hud.BoxRect(SkillId.Hop), TileRect(Train.GuideHop) };
                case Step.Kill: return () => { var r = new List<Rect>(Chip(GuideVictim)) { hud.BoxRect(SkillId.Stealth) }; return r; };
                default: return null; // End your turn: the card in the centre
            }
        }

        // A click (or the pad's A) on the floor: only the step's own move goes through while the guide runs.
        bool GuideAllows(Cell tile)
        {
            switch (GuideNow())
            {
                case Step.Walk: return !leaping && !hopping && !throwing && KillMode == null && tile == Train.GuideWindow;
                case Step.EndTurn: return false;
                case Step.Hop: return hopping && tile == Train.GuideHop;
                case Step.Kill: return KillMode == Act.QuietKill && c.EnemyAt(tile) == GuideVictim;
                default: return true;
            }
        }

        // The banner while nothing is being targeted: the step's hint (no Esc Cancel).
        (string name, string hint)? GuideHint()
        {
            var step = GuideNow();
            if (step == null || busy) return null;
            var g = Tutorial.GuideCards[(int)step.Value];
            return ("Tutorial", Pad.Active ? Pad.Label(g.padHint) : g.hint);
        }
    }
}
