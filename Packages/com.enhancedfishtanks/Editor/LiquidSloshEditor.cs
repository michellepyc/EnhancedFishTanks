using EnhancedFishtanks.Liquid;
using EnhancedFishtanks.Tank;
using UnityEditor;
using UnityEngine;

namespace EnhancedFishtanks.Editor
{
    /// <summary>
    /// Inspector for <see cref="LiquidSlosh"/>: the default fields, Empty / Half / Full buttons, and in play mode a
    /// live readout of the liquid (amount, what has poured out, wave height, lift-off) and of the tank's agitation,
    /// for tuning things that react to the tank without writing debug code.
    /// </summary>
    [CustomEditor(typeof(LiquidSlosh))]
    public sealed class LiquidSloshEditor : UnityEditor.Editor
    {
        // Litres per cubic metre, for the readout.
        private const float LitresPerCubicMetre = 1000f;

        private SerializedProperty _fillLevel01;

        /// <summary>Repaints every frame in play mode so the readout stays live.</summary>
        public override bool RequiresConstantRepaint()
        {
            return Application.isPlaying;
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            DrawDefaultInspector();

            EditorGUILayout.Space();
            EditorGUILayout.BeginHorizontal();
            FillButton("Empty", 0f);
            FillButton("Half", 0.5f);
            FillButton("Full", 1f);
            EditorGUILayout.EndHorizontal();

            if (Application.isPlaying)
            {
                DrawReadout((LiquidSlosh)target);
            }
        }

        private void OnEnable()
        {
            _fillLevel01 = serializedObject.FindProperty("_fillLevel01");
        }

        /// <summary>A button that sets the fill (through the serialized field, so it can be undone).</summary>
        private void FillButton(string label, float fill)
        {
            if (GUILayout.Button(label) && _fillLevel01 != null)
            {
                _fillLevel01.floatValue = fill;
                serializedObject.ApplyModifiedProperties();
            }
        }

        private static void DrawReadout(LiquidSlosh slosh)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Live", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                float litres = slosh.LiquidVolume * LitresPerCubicMetre;
                float maximum = slosh.MaximumVolume * LitresPerCubicMetre;
                EditorGUILayout.LabelField("Liquid", $"{litres:F3} L of {maximum:F3} L ({slosh.FillLevel01:P1})");

                var pour = slosh.GetComponent<LiquidPour>();
                if (pour != null)
                {
                    string state = pour.IsPouring ? "pouring" : "not pouring";
                    EditorGUILayout.LabelField("Poured out", $"{pour.PouredVolume * LitresPerCubicMetre:F3} L ({state})");
                }

                var motion = slosh.GetComponent<TankMotionState>();
                if (motion != null)
                {
                    EditorGUILayout.LabelField("Agitation", motion.Agitation.ToString("F3"));
                }

                EditorGUILayout.LabelField("Wave height (peak)", $"{slosh.PeakSurfaceRise * 1000f:F1} mm");
                EditorGUILayout.LabelField("Room for waves", $"{slosh.Headroom * 1000f:F1} mm");
                EditorGUILayout.LabelField("Lifted off the floor", $"{slosh.LiftGap * 1000f:F1} mm");
            }
        }
    }
}
