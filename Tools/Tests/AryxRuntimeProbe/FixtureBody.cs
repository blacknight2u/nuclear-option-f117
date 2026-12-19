using System;
using UnityEngine;

// The checks assign a velocity and let game code read it back in the same frame.
// The fixtures are inactive copies of the prefab, and the report line from
// DescribeInactiveBodies records whether this Unity version keeps a velocity
// assigned to an inactive body. An active stand-in body keeps it on every version.
internal static class FixtureBody
{
    internal static Rigidbody Create(string name)
    {
        var body = new GameObject(name).AddComponent<Rigidbody>();
        body.useGravity = false;
        body.detectCollisions = false;
        return body;
    }

    internal static void SetVelocity(Rigidbody body, Vector3 velocity)
    {
        body.linearVelocity = velocity;
        if ((body.linearVelocity - velocity).sqrMagnitude > 1e-6f)
            throw new Exception("Test fixture: the stand-in body did not keep its assigned velocity " + velocity);
    }

    internal static void Release(Rigidbody body)
    {
        body.linearVelocity = Vector3.zero;
        UnityEngine.Object.Destroy(body.gameObject);
    }

    internal static string DescribeInactiveBodies()
    {
        var holder = new GameObject("InactiveVelocityCheck");
        holder.SetActive(false);
        var body = holder.AddComponent<Rigidbody>();
        body.linearVelocity = Vector3.forward;
        bool kept = body.linearVelocity.sqrMagnitude > .5f;
        UnityEngine.Object.Destroy(holder);
        return "Unity " + Application.unityVersion + ": an inactive rigidbody keeps an assigned velocity=" + kept;
    }
}
