using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static F117AuthoringUtil;

// Where the pilot sees the two cockpit warning lamps that F117StockSystems.InstallWarningLights
// makes (missile warning: CockpitWarningLight material; terrain warning: TerrainWarningLight).
// Stock cockpits have small lamps on the glare shield in the pilot's forward view. The F-117's
// HUD base is that place: a flat face just under the HUD, about 12.3 degrees below the boresight in
// the default view (eye at 1.42 m). Each lamp is found by casting a ray from the cockpit eye at its direction onto
// the cockpit mesh, and laid flush on the face it hits (3 mm proud, facing the eye), missile lamp
// left of the centre line, terrain lamp right. Only the lamps' place and their quad size change;
// the lamps, materials and the CockpitWarningLights wiring stay as F117StockSystems made them.
// If a ray finds no flat face (model change), the lamp stays where F117StockSystems put it and
// the build log says so.
internal static class F117CockpitLamps
{
    private const string EyeName = "F117_CockpitViewPoint";
    private const string CockpitBodyName = "F117_Cockpit_Mesh";
    // Degrees below the boresight, from the raised eye (y 1.42, z 5.2) to the face point
    // (y 1.3260, z 5.6308). Was -8.44 from the 1.39 m eye; same physical spot.
    private const float Elevation = -12.30f;
    private const float Azimuth = 1.66f;      // degrees either side of the centre line
    private const float LampWidth = 0.020f;
    private const float LampHeight = 0.009f;
    private const float Clearance = 0.003f;
    private const float MinimumDistance = 0.25f;
    private const float MaximumDistance = 0.8f;
    private const float FlatTolerance = 0.002f;

    internal static string Place(GameObject root)
    {
        Transform eye = FindDeep(root.transform, EyeName);
        Transform body = FindDeep(root.transform, CockpitBodyName);
        Transform missile = FindDeep(root.transform, F117StockSystems.MissileLampName);
        Transform terrain = FindDeep(root.transform, F117StockSystems.TerrainLampName);
        MeshFilter bodyFilter = body == null ? null : body.GetComponent<MeshFilter>();
        if (eye == null || bodyFilter == null || bodyFilter.sharedMesh == null || missile == null || terrain == null)
            return Warn("not moved: the eye, the cockpit mesh or a lamp is missing");

        Matrix4x4 toRoot = root.transform.worldToLocalMatrix * body.localToWorldMatrix;
        Vector3[] points = bodyFilter.sharedMesh.vertices.Select(vertex => toRoot.MultiplyPoint3x4(vertex)).ToArray();
        int[] triangles = bodyFilter.sharedMesh.triangles;
        Vector3 origin = root.transform.InverseTransformPoint(eye.position);

        var placed = new List<string>();
        foreach (KeyValuePair<Transform, float> lamp in new[]
                 {
                     new KeyValuePair<Transform, float>(missile, -Azimuth),
                     new KeyValuePair<Transform, float>(terrain, Azimuth)
                 })
        {
            Vector3 direction = Direction(lamp.Value, Elevation);
            if (!Cast(points, triangles, origin, direction, out float distance, out Vector3 normal) ||
                distance < MinimumDistance || distance > MaximumDistance)
                return Warn("not moved: no cockpit face " + MinimumDistance + ".." + MaximumDistance + " m from the eye at " +
                    lamp.Value.ToString("0.00") + " / " + Elevation.ToString("0.00") + " degrees");
            if (Vector3.Dot(normal, direction) > 0f)
                normal = -normal;
            Vector3 hit = origin + direction * distance;
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, normal).normalized;
            Vector3 right = Vector3.Cross(up, normal);
            // The whole lamp must lie on the same flat face.
            foreach (Vector2 corner in new[] { new Vector2(-1f, -1f), new Vector2(-1f, 1f), new Vector2(1f, 1f), new Vector2(1f, -1f) })
            {
                Vector3 target = hit + right * (corner.x * LampWidth * 0.5f) + up * (corner.y * LampHeight * 0.5f);
                Vector3 toCorner = (target - origin).normalized;
                if (!Cast(points, triangles, origin, toCorner, out float cornerDistance, out _) ||
                    Mathf.Abs(Vector3.Dot(origin + toCorner * cornerDistance - hit, normal)) > FlatTolerance)
                    return Warn("not moved: the face at " + lamp.Value.ToString("0.00") + " degrees is smaller than the lamp");
            }
            Vector3 position = hit + normal * Clearance;
            lamp.Key.position = root.transform.TransformPoint(position);
            lamp.Key.rotation = root.transform.rotation * Quaternion.LookRotation(-normal, up);
            Resize(lamp.Key.GetComponent<MeshFilter>());
            placed.Add(lamp.Key.name + " at " + position.ToString("F4") + " facing " + normal.ToString("F3") +
                ", " + distance.ToString("F3") + " m from the eye");
        }
        return string.Join("; ", placed);
    }

    private static string Warn(string message)
    {
        Debug.LogWarning("F-117 cockpit lamps " + message + "; they stay where F117StockSystems put them.");
        return message;
    }

    // Aircraft axes: x right, y up, z forward; the default cockpit view looks along +z.
    private static Vector3 Direction(float azimuth, float elevation)
    {
        float az = azimuth * Mathf.Deg2Rad, el = elevation * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el)).normalized;
    }

    // Nearest hit of the ray on the mesh (both faces), Moller-Trumbore.
    private static bool Cast(Vector3[] points, int[] triangles, Vector3 origin, Vector3 direction,
        out float distance, out Vector3 normal)
    {
        distance = float.MaxValue;
        normal = Vector3.zero;
        for (int index = 0; index + 2 < triangles.Length; index += 3)
        {
            Vector3 a = points[triangles[index]], b = points[triangles[index + 1]], c = points[triangles[index + 2]];
            Vector3 ab = b - a, ac = c - a;
            Vector3 p = Vector3.Cross(direction, ac);
            float determinant = Vector3.Dot(ab, p);
            if (Mathf.Abs(determinant) < 1e-12f)
                continue;
            float inverse = 1f / determinant;
            Vector3 t = origin - a;
            float u = Vector3.Dot(t, p) * inverse;
            if (u < 0f || u > 1f)
                continue;
            Vector3 q = Vector3.Cross(t, ab);
            float v = Vector3.Dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f)
                continue;
            float along = Vector3.Dot(ac, q) * inverse;
            if (along > 1e-4f && along < distance)
            {
                distance = along;
                normal = Vector3.Cross(ab, ac).normalized;
            }
        }
        return distance < float.MaxValue;
    }

    // The lamp quad (an asset F117StockSystems made for this lamp) at the lamp size, facing local -z.
    private static void Resize(MeshFilter filter)
    {
        if (filter == null || filter.sharedMesh == null)
            throw new InvalidOperationException("A cockpit warning lamp has no mesh.");
        Mesh mesh = filter.sharedMesh;
        float halfWidth = LampWidth * 0.5f, halfHeight = LampHeight * 0.5f;
        mesh.vertices = new[]
        {
            new Vector3(-halfWidth, -halfHeight, 0f), new Vector3(-halfWidth, halfHeight, 0f),
            new Vector3(halfWidth, halfHeight, 0f), new Vector3(halfWidth, -halfHeight, 0f)
        };
        mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);
    }
}
