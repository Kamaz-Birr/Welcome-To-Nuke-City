using System;
using System.Collections.Generic;
using UnityEngine;

namespace NukeCity.Vehicles
{
    /// <summary>
    /// The pool of cars: the ones the player chooses from on the car select
    /// screen, and the ones the AI drivers race in. Built by
    /// Assets/Editor/CarBuilder.cs from Assets/Editor/CarSpecs.cs.
    /// </summary>
    [CreateAssetMenu(menuName = "Nuke City/Car Catalog")]
    public class CarCatalog : ScriptableObject
    {
        public const string DefaultId = "NukeHatch";

        [Serializable]
        public class Entry
        {
            public string id;
            public string displayName;
            public GameObject prefab;
            [TextArea] public string blurb;
            public string layout;        // "Mid engine, all-wheel drive"
            public string engine;        // "3.0 twin-turbo V6"
            public int powerHp;
            public int weightKg;
            public int topSpeedKmh;
            [Tooltip("The real car its size is taken from")]
            public string sizedAfter;
            [Tooltip("For the car select screen")]
            public Texture2D picture;
        }

        public List<Entry> cars = new List<Entry>();

        public Entry Find(string id)
        {
            return string.IsNullOrEmpty(id) ? null : cars.Find(c => c.id == id);
        }

        public int IndexOf(string id)
        {
            return cars.FindIndex(c => c.id == id);
        }
    }
}
