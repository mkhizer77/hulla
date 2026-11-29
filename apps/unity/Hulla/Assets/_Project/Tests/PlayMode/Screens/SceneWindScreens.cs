#if UNITY_EDITOR
using System.Collections;
using System.IO;
using Hulla.Presentation.Theme;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Hulla.Screens.Tests
{
    /// <summary>
    /// The wind in Home's scene, drawn on a phone-sized panel. With no movement the patches must lie
    /// exactly over the still picture; with movement the kites and flags must have moved and the rest
    /// must not. HULLA_SNAPSHOT_DIR also writes the frames as PNGs.
    /// </summary>
    public sealed class SceneWindScreens
    {
        private const int Width = 1080;
        private const int Height = 2400;

        [UnityTest]
        public IEnumerator ThePatchesLieExactlyOverTheSceneAndOnlyKitesAndFlagsMove()
        {
            var host = new GameObject("scene-wind");
            var texture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            var settings = Object.Instantiate(AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset"));
            settings.targetTexture = texture;
            settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            settings.scale = 1;
            var document = host.AddComponent<UIDocument>();
            document.panelSettings = settings;
            yield return null;
            var root = document.rootVisualElement;
            root.style.width = Width;
            root.style.height = Height;
            ScreenCases.Skin(root, Hulla.Application.Settings.TableSkin.Basant);
            for (var frame = 0; frame < 4; frame++)
            {
                yield return null;
            }

            var still = Read(texture, "wind-still");
            var wind = new SceneWind(reduceMotion: true) { Strength = 0f };
            root.Insert(0, wind);
            wind.Advance(0f);
            for (var frame = 0; frame < 4; frame++)
            {
                yield return null;
            }

            var placed = Read(texture, "wind-placed");
            Assert.Less(Changed(still, placed, 0, Height), 0.002f, "with no movement the patches match the picture under them");

            wind.Strength = 1f;
            wind.Advance(2.5f);
            for (var frame = 0; frame < 4; frame++)
            {
                yield return null;
            }

            var early = Read(texture, "wind-2s");
            wind.Advance(3f);
            for (var frame = 0; frame < 4; frame++)
            {
                yield return null;
            }

            var later = Read(texture, "wind-5s");
            Assert.Greater(Changed(early, later, 0, Height), 0.002f, "the kites and flags moved");
            // The bottom fifth of the scene is rooftop with no kite and no flags: it never changes.
            Assert.AreEqual(0f, Changed(still, later, 0, Height / 5), "the rest of the scene is still");
            Object.Destroy(host);
            Object.Destroy(settings);
            texture.Release();
            Object.Destroy(texture);
        }

        /// <summary>The share of pixels that differ between two frames, in rows [fromRow, toRow) counted from the bottom.</summary>
        private static float Changed(Color32[] a, Color32[] b, int fromRow, int toRow)
        {
            var changed = 0;
            for (var i = fromRow * Width; i < toRow * Width; i++)
            {
                if (Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b) > 24)
                {
                    changed++;
                }
            }

            return changed / (float)((toRow - fromRow) * Width);
        }

        private static Color32[] Read(RenderTexture texture, string name)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = texture;
            var pixels = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
            pixels.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
            pixels.Apply();
            RenderTexture.active = previous;
            var dir = System.Environment.GetEnvironmentVariable("HULLA_SNAPSHOT_DIR");
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), pixels.EncodeToPNG());
            }

            var data = pixels.GetPixels32();
            Object.Destroy(pixels);
            return data;
        }
    }
}
#endif
