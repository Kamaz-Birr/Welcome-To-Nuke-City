using System;
using UnityEngine;

namespace NukeCity.Tracks
{
    /// <summary>
    /// Every circuit the game can race on: its data from tools/osm/build_track.py
    /// and how it is presented. Built by Nuke City/Build Circuit Catalog from the
    /// folders under Assets/Tracks; the menu offers these, and the race scene
    /// loads whichever one was chosen.
    /// </summary>
    [CreateAssetMenu(menuName = "Nuke City/Circuit Catalog")]
    public class CircuitCatalog : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public string id;
            public string displayName;
            [TextArea] public string blurb;
            [Tooltip("Laps in a race")]
            public int raceLaps = 2;
            public float lengthKm;
            public TextAsset track;
            public TextAsset roads;
            public TextAsset scenery;
            public Texture2D ground;
        }

        public Entry[] circuits = Array.Empty<Entry>();

        public Entry Find(string id)
        {
            foreach (Entry e in circuits)
                if (e != null && string.Equals(e.id, id, StringComparison.OrdinalIgnoreCase))
                    return e;
            return null;
        }
    }
}
