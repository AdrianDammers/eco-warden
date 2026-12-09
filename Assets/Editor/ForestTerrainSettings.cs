using System;
using UnityEngine;

internal sealed class ForestTerrainSettings : ScriptableObject
{
    [Serializable]
    internal sealed class Parameters
    {
        public const float DefaultLacunarity = 2f;
        public const float DefaultPersistence = 0.28f;
        public const int DefaultOctaves = 3;
        public const int DefaultSeed = 2026;

        public int seed = DefaultSeed;

        public float scale = 5f;
        public int octaves = DefaultOctaves;
        public float lacunarity = DefaultLacunarity;
        public float persistence = DefaultPersistence;
        public AnimationCurve heightCurve = new AnimationCurve(
            new Keyframe(0f, 0f),
            new Keyframe(0.45f, 0.28f, 0.96f, 0.96f),
            new Keyframe(0.70f, 0.74f, 1.45f, 1.45f),
            new Keyframe(1f, 1f, 0.3f, 0.3f));
        public float valleyRelief = 24f;
        public float outerRelief = 200f;
        public float valleyRadius = 145f;
        public float transitionEnd = 300f;
        public int lakeCount = 3;
        public float lakeMinRadius = 34f;
        public float lakeMaxRadius = 52f;

        public Parameters Copy()
        {
            var copy = JsonUtility.FromJson<Parameters>(JsonUtility.ToJson(this));
            copy.RestoreLegacyValleyDefaults();
            return copy;
        }

        public void RestoreLegacyValleyDefaults()
        {
            // Saved settings from before the valley controls have no end distance.
            if (transitionEnd > 0f)
                return;

            var defaults = new Parameters();
            valleyRelief = defaults.valleyRelief;
            outerRelief = defaults.outerRelief;
            valleyRadius = defaults.valleyRadius;
            transitionEnd = defaults.transitionEnd;
        }
    }

    [SerializeField] internal Parameters values = new Parameters();
}
