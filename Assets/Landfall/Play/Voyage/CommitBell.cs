using System;
using System.Collections.Generic;
using Landfall.Common;
using TMPro;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// A small brass bell on a wooden foot beside the beat selector. Gripping it strikes it: it swings, sounds and
    /// raises <see cref="Struck"/>. The voyage uses it in beat 8 to commit a fix; the score stands above it as a number.
    /// </summary>
    public sealed class CommitBell : MonoBehaviour
    {
        public static readonly Vector3 TablePosition = new Vector3(-0.43f, DeskLayout.TableTopY, 0.398f);  // foot clear of the front fiddle
        const float SwingDeg = 9f, SwingHz = 2.2f, SwingDecay = 2.5f;

        public event Action Struck;

        public GripControl Grip { get; private set; }

        /// <summary>The score label above the bell (empty when hidden).</summary>
        public TextMeshPro Score { get; private set; }

        Transform m_Bell;
        float m_SwingTime = -1f;

        public static CommitBell Install(Transform boatRoot, Rig rig)
        {
            var go = new GameObject("Commit bell");
            go.SetActive(false); // the collider must exist before XRI wakes the control
            go.transform.SetParent(boatRoot, false);
            go.transform.localPosition = TablePosition;
            var b = go.AddComponent<CommitBell>();
            b.Build(rig);
            go.SetActive(true);
            return b;
        }

        void Build(Rig rig)
        {
            KitMeshes.CreateRenderer("Foot", transform,
                KitMeshes.Lathe(KitMeshes.CylinderProfile(0.026f, 0.007f, 0.002f), 48, name: "Bell foot"),
                InstrumentMaterials.Get(InstrumentMaterials.Wood));

            var pivot = new GameObject("Bell pivot").transform;
            pivot.SetParent(transform, false);
            pivot.localPosition = new Vector3(0f, 0.007f, 0f);
            var col = pivot.gameObject.AddComponent<SphereCollider>();
            col.radius = 0.028f;
            col.center = new Vector3(0f, 0.026f, 0f);
            Grip = pivot.gameObject.AddComponent<GripControl>();
            Grip.interactionManager = rig != null ? rig.InteractionManager : null;
            Grip.Grabbed += _ => Strike();

            m_Bell = new GameObject("Bell").transform;
            m_Bell.SetParent(pivot, false);
            var profile = new List<Vector2>
            {
                new Vector2(0f, 0.001f), new Vector2(0.0215f, 0.001f), new Vector2(0.0225f, 0.003f), new Vector2(0.0195f, 0.008f),
                new Vector2(0.0150f, 0.016f), new Vector2(0.0130f, 0.026f), new Vector2(0.0115f, 0.033f), new Vector2(0.0080f, 0.0375f),
                new Vector2(0.0030f, 0.0395f), new Vector2(0.0025f, 0.043f), new Vector2(0.0042f, 0.0455f), new Vector2(0.0035f, 0.049f), new Vector2(0f, 0.050f),
            };
            KitMeshes.CreateRenderer("Bell body", m_Bell, KitMeshes.Lathe(profile, 48, name: "Bell"), InstrumentMaterials.Get(InstrumentMaterials.Brass));

            Score = KitText.CreateLabel(transform, "", 0.011f, new Color(1f, 0.93f, 0.80f), name: "Score");
            Score.transform.localPosition = new Vector3(0f, 0.085f, 0.01f);
        }

        /// <summary>Strikes the bell (also what a grip does).</summary>
        public void Strike()
        {
            m_SwingTime = 0f;
            InstrumentAudio.PlayIfAvailable(InstrumentSound.Mark, m_Bell.position, 1.5f);
            Grip.Holder?.Pulse(0.4f, 0.05f);
            Struck?.Invoke();
        }

        public void ShowScore(string text) => Score.text = text ?? "";

        void Update()
        {
            if (m_SwingTime < 0f) return;
            m_SwingTime += Time.deltaTime;
            float a = SwingDeg * Mathf.Exp(-SwingDecay * m_SwingTime) * Mathf.Sin(2f * Mathf.PI * SwingHz * m_SwingTime);
            m_Bell.localRotation = Quaternion.Euler(a, 0f, 0f);
            if (m_SwingTime > 3f) { m_SwingTime = -1f; m_Bell.localRotation = Quaternion.identity; }
        }
    }
}
