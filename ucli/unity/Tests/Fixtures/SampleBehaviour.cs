using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ucli.Tests
{
    public enum SampleMode { Idle, Running }

    [Serializable]
    public class SampleData
    {
        public int value;
        public SampleData next;
    }

    /// <summary>Target of the reflection tests: one member of each kind UcliPath has to reach.</summary>
    public class SampleBehaviour : MonoBehaviour
    {
        public static int Counter;

        public int health = 10;
        public Vector3 offset;
        public SampleMode mode;
        public List<string> names = new List<string> { "a", "b" };
        public Dictionary<string, int> scores = new Dictionary<string, int> { { "alice", 3 } };
        public SampleBehaviour other;
        public GameObject target;
        public Transform targetTransform;
        public SampleData data = new SampleData();
        public bool pinged;
        private int secret = 7;

        public int SecretPlusOne => secret + 1;

        public int Add(int a, int b) => a + b;

        public string Echo(string text) => text;

        public void Ping() { pinged = true; }

        public int Fail() { throw new InvalidOperationException("boom"); }
    }
}
