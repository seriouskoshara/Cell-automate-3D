using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class BlockMotion
{
    [Serializable]
    public class Key
    {
        public float time;
        public List<BlockModel.JointAngle> joints = new List<BlockModel.JointAngle>();
    }

    [Serializable]
    public class Marker
    {
        public float time;
        public string name;
    }

    public string name;
    public float duration = 1;
    public bool loop, smooth = true;
    public List<Key> keys = new List<Key>();
    public List<Marker> events = new List<Marker>();

    public Key At(float time) => keys.Find(k => Mathf.Abs(k.time - time) < .0001f);

    public void SetKey(float time, BlockModel.SavedPose pose, int only = 0)
    {
        var key = At(time);
        if (key == null)
        {
            key = new Key { time = time };
            keys.Add(key);
            keys.Sort((a,b) => a.time.CompareTo(b.time));
        }
        key.joints.RemoveAll(j => only == 0 || j.id == only);
        foreach (var j in pose.joints)
            if (only == 0 || j.id == only) key.joints.Add(j);
    }

    public void Resize(float seconds)
    {
        seconds = Mathf.Max(.01f, seconds);
        float scale = seconds / duration;
        foreach (var k in keys) k.time = Mathf.Min(seconds, k.time * scale);
        foreach (var e in events) e.time = Mathf.Min(seconds, e.time * scale);
        duration = seconds;
    }

    // Sample sparse joint tracks independently. Euler interpolation respects joint stops.
    public void Sample(BlockModel model, float time, Dictionary<int,Vector3> result)
    {
        result.Clear();
        foreach (var part in model.parts)
        {
            float before = float.NegativeInfinity, after = float.PositiveInfinity;
            float first = -1, last = -1;
            Vector3 a = default, b = default, start = default, end = default;
            foreach (var key in keys)
            {
                foreach (var j in key.joints)
                {
                    if (j.id != part.id) continue;
                    if (first < 0) { first = key.time; start = j.degrees; }
                    last = key.time;
                    end = j.degrees;
                    if (key.time <= time) { before = key.time; a = j.degrees; }
                    if (key.time >= time) { after = key.time; b = j.degrees; }
                    break;
                }
                if (!float.IsPositiveInfinity(after)) break;
            }
            if (first < 0) continue;
            if (float.IsNegativeInfinity(before))
            {
                if (loop)
                {
                    for (int i = keys.Count - 1; i >= 0; i--)
                    {
                        foreach (var j in keys[i].joints)
                            if (j.id == part.id) { before = keys[i].time - duration; a = j.degrees; break; }
                        if (!float.IsNegativeInfinity(before)) break;
                    }
                }
                else { before = first; a = start; }
            }
            if (float.IsPositiveInfinity(after))
            {
                after = loop ? first + duration : last;
                b = loop ? start : end;
            }
            float t = Mathf.InverseLerp(before, after, time);
            if (smooth) t = t*t*(3-2*t);
            result[part.id] = part.Limit(Vector3.Lerp(a,b,t));
        }
    }

    public float Advance(float time, float delta, Action<string> onEvent)
    {
        if (duration <= 0) return 0;
        float next = time + Mathf.Max(0, delta);
        while (true)
        {
            foreach (var e in events)
                if (e.time > time && e.time <= next) onEvent?.Invoke(e.name);
            if (!loop || next < duration) return Mathf.Min(next, duration);
            next -= duration;
            time = -1;
        }
    }
}
