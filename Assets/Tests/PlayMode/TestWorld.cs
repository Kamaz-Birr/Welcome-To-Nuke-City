using System.Collections;
using NukeCity.Vehicles;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace NukeCity.Tests
{
    /// <summary>Shared setup for the tests: a flat world, the car, and waiting a number of physics steps.</summary>
    public static class TestWorld
    {
        public const string CarDir = "Assets/Prefabs/Cars/";
        public const string CarPrefab = CarDir + "NukeHatch.prefab";
        public const float Gravity = 9.81f;

        /// <summary>
        /// An endless flat floor on the World layer, its top at y = 0. It carries
        /// the audio listener (the cars' engines play; set AudioListener.volume
        /// to hear them): without one Unity logs a complaint every frame, which
        /// pushes the test reports out of the console.
        /// </summary>
        public static GameObject Floor()
        {
            var floor = new GameObject("Floor") { layer = Layers.World };
            var box = floor.AddComponent<BoxCollider>();
            box.size = new Vector3(20000f, 1f, 20000f);
            box.center = new Vector3(0f, -0.5f, 0f);
            if (Object.FindAnyObjectByType<AudioListener>() == null)
                floor.AddComponent<AudioListener>();
            return floor;
        }

        /// <summary>A car of the pool (the Nuke Hatch unless named), on the floor.</summary>
        public static Vehicle Car(Vector3 position, bool playerControlled, string carId = null)
        {
#if UNITY_EDITOR
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(carId == null ? CarPrefab : CarDir + carId + ".prefab");
#else
            GameObject prefab = null;
#endif
            var go = Object.Instantiate(prefab, position, Quaternion.identity);
            var car = go.GetComponent<Vehicle>();
            car.playerControlled = playerControlled;
            return car;
        }

        /// <summary>Waits this many seconds of physics, one fixed step at a time.</summary>
        public static IEnumerator Ticks(float seconds)
        {
            int n = Mathf.RoundToInt(seconds / Time.fixedDeltaTime);
            for (int i = 0; i < n; i++)
                yield return new WaitForFixedUpdate();
        }

        /// <summary>The car's heading as a yaw angle, radians (from its physics pose).</summary>
        public static float Yaw(Vehicle car)
        {
            Vector3 f = car.Body.rotation * Vector3.forward;
            return Mathf.Atan2(f.x, f.z);
        }

        /// <summary>a - b, the short way round, radians.</summary>
        public static float AngleDifference(float a, float b)
        {
            return Mathf.Repeat(a - b + Mathf.PI, 2f * Mathf.PI) - Mathf.PI;
        }

        public static float SideslipDeg(Vehicle car)
        {
            Vector3 v = car.Body.linearVelocity;
            if (v.magnitude < 2f)
                return 0f;
            Quaternion r = car.Body.rotation;
            return Mathf.Rad2Deg * Mathf.Atan2(Vector3.Dot(v, r * Vector3.right), Vector3.Dot(v, r * Vector3.forward));
        }
    }
}
