using System;
using System.Collections.Generic;
using Landfall.Common;
using TMPro;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// The brass beat selector at the front-left corner of the chart table: a dial plate engraved 1 to 8 and a knurled
    /// knob with a pointer. Grip the knob and twist; it clicks through the unlocked positions and stops hard at the
    /// last one (locked numbers are engraved faintly). Letting go on another number raises <see cref="Chosen"/>.
    /// Positions run clockwise from 1 at lower left to 8 at lower right as the player sees the table.
    /// </summary>
    public sealed class BeatSelector : MonoBehaviour
    {
        public static readonly Vector3 TablePosition = new Vector3(-0.528f, DeskLayout.TableTopY, 0.416f);
        public const int Positions = 8;
        public const float StartDeg = -135f, SpanDeg = 270f;
        const float PlateRadius = 0.044f, PlateHeight = 0.006f, DialRadius = 0.0395f, NumberRadius = 0.032f, NumberCap = 0.0068f;
        const float KnobHeight = 0.017f;
        static readonly Color Engraved = new Color(0.10f, 0.07f, 0.035f, 1f);
        static readonly Color EngravedFaint = new Color(0.10f, 0.07f, 0.035f, 0.35f);

        /// <summary>Raised when the knob is released on an unlocked position other than the current beat.</summary>
        public event Action<int> Chosen;

        public GripControl Knob { get; private set; }

        Transform m_KnobVisual;
        readonly List<TextMeshPro> m_Numbers = new List<TextMeshPro>();
        int m_Current = 1, m_Unlocked = 1, m_Detent = 1;
        double m_Raw;
        bool m_AtStop;
        float m_Angle;

        /// <summary>Pointer angle of a position, degrees clockwise from the far side of the table (+Z) seen from above.</summary>
        public static float AngleOf(int position) => StartDeg + (position - 1) * SpanDeg / (Positions - 1);

        public static BeatSelector Install(Transform boatRoot, Rig rig)
        {
            var go = new GameObject("Beat selector");
            go.SetActive(false); // the knob's collider must exist before XRI wakes it
            go.transform.SetParent(boatRoot, false);
            go.transform.localPosition = TablePosition;
            var s = go.AddComponent<BeatSelector>();
            s.Build(rig);
            go.SetActive(true);
            return s;
        }

        void Build(Rig rig)
        {
            KitMeshes.CreateRenderer("Plate", transform,
                KitMeshes.Lathe(KitMeshes.CylinderProfile(PlateRadius, PlateHeight, 0.0015f), 64, name: "Selector plate"),
                InstrumentMaterials.Get(InstrumentMaterials.Brass));
            // Enamelled chapter ring inset in the brass, so the numerals read dark on white from where the player stands.
            KitMeshes.CreateRenderer("Dial", transform,
                KitMeshes.Lathe(KitMeshes.CylinderProfile(DialRadius, PlateHeight + 0.0003f, 0.0004f), 64, name: "Selector dial"),
                InstrumentMaterials.Get(InstrumentMaterials.DialWhite));

            // Numerals stand upright for the player at the table (their tops point away from the standing position).
            var fromPlayer = new Vector3(TablePosition.x, 0f, TablePosition.z); // the player stands at the BoatRoot origin
            var upright = Quaternion.Euler(90f, Mathf.Atan2(fromPlayer.x, fromPlayer.z) * Mathf.Rad2Deg, 0f);
            for (int k = 1; k <= Positions; k++)
            {
                float a = AngleOf(k) * Mathf.Deg2Rad;
                var label = KitText.CreateLabel(transform, k.ToString(), NumberCap, Engraved, name: "Number " + k);
                label.transform.SetLocalPositionAndRotation(
                    new Vector3(Mathf.Sin(a) * NumberRadius, PlateHeight + 0.0006f, Mathf.Cos(a) * NumberRadius), upright);
                label.fontStyle = FontStyles.Bold;
                m_Numbers.Add(label);
            }

            var pivot = new GameObject("Knob pivot").transform;
            pivot.SetParent(transform, false);
            pivot.localPosition = new Vector3(0f, PlateHeight, 0f);
            var col = pivot.gameObject.AddComponent<CapsuleCollider>();
            col.radius = 0.02f;
            col.height = 0.04f;
            col.center = new Vector3(0f, 0.012f, 0f);
            Knob = pivot.gameObject.AddComponent<GripControl>();
            Knob.interactionManager = rig != null ? rig.InteractionManager : null;
            Knob.TwistAxis = Vector3.up;
            Knob.Grabbed += _ => { m_Raw = AngleOf(m_Current); m_Detent = m_Current; m_AtStop = false; };
            Knob.HeldUpdate += OnHeld;
            Knob.Released += _ => { if (m_Detent != m_Current) Chosen?.Invoke(m_Detent); };

            m_KnobVisual = new GameObject("Knob").transform;
            m_KnobVisual.SetParent(pivot, false);
            float h = KnobHeight;
            var knob = new List<Vector2> { new Vector2(0f, 0f), new Vector2(0.0145f, 0f), new Vector2(0.015f, 0.002f), new Vector2(0.0122f, 0.004f),
                new Vector2(0.0122f, h - 0.004f), new Vector2(0.0108f, h - 0.002f), new Vector2(0.0055f, h - 0.0005f), new Vector2(0f, h) };
            KitMeshes.CreateRenderer("Knob body", m_KnobVisual,
                KitMeshes.Lathe(knob, 48, (a, y) => y > 0.005f && y < h - 0.004f ? 1f + 0.05f * Mathf.Sign(Mathf.Cos(a * 24f)) : 1f, name: "Selector knob"),
                InstrumentMaterials.Get(InstrumentMaterials.BrassDark));
            var pointer = KitMeshes.CreateRenderer("Pointer", m_KnobVisual,
                KitMeshes.RoundedBox(new Vector3(0.0035f, 0.003f, 0.012f), 0.0012f, name: "Selector pointer"),
                InstrumentMaterials.Get(InstrumentMaterials.Brass));
            pointer.transform.localPosition = new Vector3(0f, 0.0021f, 0.0185f);

            m_Angle = AngleOf(m_Current);
            Apply();
        }

        /// <summary>Shows the current beat and how far the dial turns.</summary>
        public void SetState(int current, int unlocked)
        {
            m_Current = Mathf.Clamp(current, 1, Positions);
            m_Unlocked = Mathf.Clamp(Mathf.Max(unlocked, m_Current), 1, Positions);
            if (!Knob.IsHeld) m_Detent = m_Current;
            for (int k = 1; k <= Positions; k++) m_Numbers[k - 1].color = k <= m_Unlocked ? Engraved : EngravedFaint;
        }

        void OnHeld(GripControl c)
        {
            m_Raw += c.TwistDeltaDeg;
            double lo = AngleOf(1), hi = AngleOf(m_Unlocked);
            bool stop = m_Raw < lo || m_Raw > hi;
            m_Raw = Math.Max(lo, Math.Min(hi, m_Raw));
            if (stop && !m_AtStop) c.Holder?.Pulse(0.5f, 0.02f);
            m_AtStop = stop;
            int k = Mathf.Clamp((int)Math.Round((m_Raw - StartDeg) / (SpanDeg / (Positions - 1))) + 1, 1, m_Unlocked);
            if (k == m_Detent) return;
            m_Detent = k;
            InstrumentAudio.PlayIfAvailable(InstrumentSound.Detent, m_KnobVisual.position, 2.5f);
            c.Holder?.Detent(1f);
        }

        void Update()
        {
            float target = Knob.IsHeld ? (float)m_Raw : AngleOf(m_Detent);
            m_Angle = Knob.IsHeld ? target : Mathf.MoveTowards(m_Angle, target, 360f * Time.deltaTime);
            Apply();
        }

        void Apply() => m_KnobVisual.localRotation = Quaternion.Euler(0f, m_Angle, 0f);
    }
}
