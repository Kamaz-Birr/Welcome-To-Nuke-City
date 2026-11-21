using UnityEngine;

namespace NukeCity.App
{
    /// <summary>
    /// The player's options, kept between runs on this machine (PlayerPrefs):
    /// master volume and graphics quality. Applied when the game starts, so
    /// they hold in every scene.
    /// </summary>
    public static class GameSettings
    {
        const string VolumeKey = "volume";
        const string QualityKey = "quality";

        public static float Volume
        {
            get => PlayerPrefs.GetFloat(VolumeKey, 0.8f);
            set
            {
                PlayerPrefs.SetFloat(VolumeKey, Mathf.Clamp01(value));
                AudioListener.volume = Mathf.Clamp01(value);
            }
        }

        public static int Quality
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(QualityKey, QualitySettings.GetQualityLevel()), 0, QualitySettings.names.Length - 1);
            set
            {
                int q = Mathf.Clamp(value, 0, QualitySettings.names.Length - 1);
                PlayerPrefs.SetInt(QualityKey, q);
                QualitySettings.SetQualityLevel(q, true);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Apply()
        {
            AudioListener.volume = Volume;
            if (PlayerPrefs.HasKey(QualityKey))
                QualitySettings.SetQualityLevel(Quality, true);
        }

        public static void Save() => PlayerPrefs.Save();
    }
}
