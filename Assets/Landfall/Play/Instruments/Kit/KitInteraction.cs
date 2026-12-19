using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;

namespace Landfall.Play
{
    /// <summary>
    /// Interaction conventions shared by <see cref="Holdable"/> and <see cref="GripControl"/>.
    /// <para><b>Selection</b> goes through XRI's interaction manager (Rig.InteractionManager), so our grabs and the desk
    /// team's interactables exclude each other: an interactor selects one thing at a time.</para>
    /// <para><b>Near only.</b> Instruments accept selection by the Near-Far interactors' near (sphere) caster and by
    /// direct interactors, never by a far ray, a poke or gaze. The rig's far ray reaches 1.0 m (table things can be
    /// far-selected if their owners allow it; the sky cannot).</para>
    /// <para><b>Colliders.</b> Primitive colliders only (Box, Sphere, Capsule; or a convex MeshCollider), non-trigger,
    /// on the interactable's GameObject or its children, physics layer Default, and no Rigidbody (we move transforms
    /// ourselves). Size them to the part the hand closes on (a handle, a wheel rim), not the whole instrument. Add them
    /// before the interactable component wakes (build the GameObject inactive, add colliders, add the component, set
    /// it up, activate), because XRI collects colliders in Awake.</para>
    /// <para><b>Interaction layers.</b> XRI's Default interaction layer (everything) for now; if a feature needs
    /// exclusivity it gets its own named layer here.</para>
    /// </summary>
    public static class KitInteraction
    {
        /// <summary>Extra reach beyond the near caster's sphere radius, metres.</summary>
        public const float NearMargin = 0.01f;

        /// <summary>True when <paramref name="interactor"/> may select <paramref name="interactable"/> by hand contact:
        /// a direct interactor, or a Near-Far interactor whose near sphere overlaps one of the interactable's colliders.
        /// Rays, poke and gaze are refused.</summary>
        public static bool IsNearInteractor(IXRInteractor interactor, XRBaseInteractable interactable)
        {
            switch (interactor)
            {
                case XRDirectInteractor _:
                    return true;
                case NearFarInteractor nearFar:
                {
                    if (!nearFar.enableNearCasting) return false;
                    var caster = nearFar.nearInteractionCaster;
                    if (caster == null) return false;
                    var origin = caster.effectiveCastOrigin != null ? caster.effectiveCastOrigin.position : nearFar.transform.position;
                    float radius = caster is SphereInteractionCaster sphere ? sphere.castRadius : 0.1f;
                    return DistanceToColliders(interactable.colliders, origin) <= radius + NearMargin;
                }
                default:
                    return false;
            }
        }

        /// <summary>Shortest distance from a point to any enabled collider in the list (infinity when none).</summary>
        public static float DistanceToColliders(List<Collider> colliders, Vector3 point)
        {
            float best = float.PositiveInfinity;
            if (colliders == null) return best;
            foreach (var c in colliders)
            {
                if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                bool closestOk = c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider m && m.convex);
                var q = closestOk ? c.ClosestPoint(point) : c.ClosestPointOnBounds(point);
                best = Mathf.Min(best, Vector3.Distance(q, point));
            }
            return best;
        }

        /// <summary>Smooth ease (C2 "smootherstep") from 0 to 1.</summary>
        public static float Ease(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }
    }
}
