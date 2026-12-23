using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CrowRuntime
{
    /// <summary>
    /// Lightweight runtime quality tuner for ARM64 handhelds (Mali GLES3):
    /// - Caps QualitySettings.shadowResolution to Medium (1024px, >2.5x the 416x234 retro output).
    /// - Clamps QualitySettings.shadowDistance to the active camera's farClipPlane + 2m so
    ///   off-screen adjacent rooms aren't rendered into shadow maps.
    /// - Caps QualitySettings.pixelLightCount to 2 so ForwardBase + the primary local light stay
    ///   per-pixel while tiny 0.4-1m prop Point Lights use fast vertex/SH shading.
    /// - In rooms with multiple simultaneous shadow-casting lights (e.g. Lounge with both a Spot
    ///   Light and Directional Light casting shadows), keeps shadows on the strongest key light
    ///   (highest shadowStrength * intensity) and disables secondary redundant shadow passes,
    ///   saving ~220 ShadowCaster draw calls + 1 full shadow map & ScreenSpaceShadows pass.
    /// </summary>
    public static class CrowPortOptimizer
    {
        private static bool _hooked;
        private static MonoBehaviour _host;

        public static void OnCameraStart(MonoBehaviour host)
        {
            if (host == null) return;
            _host = host;
            ApplyQuality(host.GetComponent<Camera>());
            if (!_hooked)
            {
                _hooked = true;
                SceneManager.sceneLoaded += OnSceneLoaded;
            }
            if (host.isActiveAndEnabled)
                host.StartCoroutine(CapShadowLightsNextFrame());
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Camera cam = _host != null ? _host.GetComponent<Camera>() : null;
            if (cam == null) cam = Camera.main;
            ApplyQuality(cam);
            if (_host != null && _host.isActiveAndEnabled)
                _host.StartCoroutine(CapShadowLightsNextFrame());
            else
                CapShadowLights();
        }

        private static IEnumerator CapShadowLightsNextFrame()
        {
            yield return null;
            CapShadowLights();
        }

        private static void ApplyQuality(Camera cam)
        {
            try
            {
                if (QualitySettings.shadowResolution > ShadowResolution.Medium)
                    QualitySettings.shadowResolution = ShadowResolution.Medium;

                if (QualitySettings.pixelLightCount > 2)
                    QualitySettings.pixelLightCount = 2;

                if (cam != null && cam.farClipPlane > 0f)
                {
                    float targetDist = Mathf.Clamp(cam.farClipPlane + 2f, 24f, 50f);
                    if (Mathf.Abs(QualitySettings.shadowDistance - targetDist) > 0.5f)
                        QualitySettings.shadowDistance = targetDist;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CrowOpt] ApplyQuality error: " + ex);
            }
        }

        private static void CapShadowLights()
        {
            try
            {
                Light[] lights = UnityEngine.Object.FindObjectsOfType<Light>(false);
                var casters = new List<Light>(4);
                for (int i = 0; i < lights.Length; i++)
                {
                    Light l = lights[i];
                    if (l != null && l.enabled && l.shadows != LightShadows.None && l.intensity > 0.01f)
                        casters.Add(l);
                }

                if (casters.Count <= 1) return;

                // Keep shadows on the strongest key shadow caster (shadowStrength * intensity)
                Light best = casters[0];
                float bestScore = best.shadowStrength * best.intensity;
                for (int i = 1; i < casters.Count; i++)
                {
                    float sc = casters[i].shadowStrength * casters[i].intensity;
                    if (sc > bestScore)
                    {
                        best = casters[i];
                        bestScore = sc;
                    }
                }

                int disabled = 0;
                for (int i = 0; i < casters.Count; i++)
                {
                    if (!ReferenceEquals(casters[i], best))
                    {
                        casters[i].shadows = LightShadows.None;
                        disabled++;
                    }
                }

                Debug.Log($"[CrowOpt] ShadowLights: kept '{best.name}' ({best.type}, str={best.shadowStrength:F2}, int={best.intensity:F2}), disabled shadows on {disabled} secondary light(s); pixelLights={QualitySettings.pixelLightCount}, shRes={QualitySettings.shadowResolution}, shDist={QualitySettings.shadowDistance:F0}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CrowOpt] CapShadowLights error: " + ex);
            }
        }
    }
}
