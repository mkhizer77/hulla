#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Hulla.Application.Services;
using Hulla.Application.Settings;
using Hulla.Application.Table;
using Hulla.Application.ViewModels;
using Hulla.Games.Thulla;
using Hulla.Presentation.Navigation;
using Hulla.Presentation.Screens.Achievements;
using Hulla.Presentation.Screens.Friends;
using Hulla.Presentation.Screens.Home;
using Hulla.Presentation.Screens.Leaderboard;
using Hulla.Presentation.Screens.Lobby;
using Hulla.Presentation.Screens.Missions;
using Hulla.Presentation.Screens.Pass;
using Hulla.Presentation.Screens.Profile;
using Hulla.Presentation.Screens.QuickPlay;
using Hulla.Presentation.Screens.Ranked;
using Hulla.Presentation.Screens.Rulebook;
using Hulla.Presentation.Screens.Settings;
using Hulla.Presentation.Screens.Shop;
using Hulla.Presentation.Text;
using Hulla.Protocol;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Hulla.Screens.Tests
{
    /// <summary>
    /// The pseudo-locale check (GDD 26.1, #65): every screen laid out on a 1080 × 1920 phone panel in
    /// en-XA (accented, 30% longer, bracketed) and ar-XB (mirrored) shows no clipped text, no text
    /// running off the screen and no raw key. A failure lists every problem; set HULLA_SNAPSHOT_DIR
    /// to also write each screen as a PNG.
    /// </summary>
    public sealed class PseudoLocaleTests
    {
        private const int Width = 1080;
        private const int Height = 1920;
        private static readonly Regex RawKey = new Regex(@"^[a-z][a-z0-9_]*(\.[A-Za-z0-9_]+)+$");

        [TearDown]
        public void TearDown() => Strings.Use(Strings.Fallback);

        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator AccentedLongerTextFitsEveryScreen() => Check("en-XA");

        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator MirroredLayoutFitsEveryScreen() => Check("ar-XB");

        [UnityTest]
        public IEnumerator MirroringReversesRowsAndRightAlignsText()
        {
            Assert.IsTrue(Strings.Use("ar-XB"));
            var host = new GameObject("rtl");
            var document = host.AddComponent<UIDocument>();
            document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset");
            yield return null;
            var root = document.rootVisualElement;
            root.EnableInClassList("rtl", Strings.RightToLeft);
            var screen = AssetDatabase.LoadAssetAtPath<ScreenCatalog>("Assets/Settings/UI/ScreenCatalog.asset").Leaderboard!.Instantiate();
            root.Add(screen);
            yield return null;
            yield return null;
            Assert.AreEqual(FlexDirection.RowReverse, screen.Q(className: "settings__top").resolvedStyle.flexDirection);
            Assert.AreEqual(TextAnchor.UpperRight, screen.Q<Label>("reset").resolvedStyle.unityTextAlign);
            root.EnableInClassList("rtl", false);
            yield return null;
            Assert.AreEqual(FlexDirection.Row, screen.Q(className: "settings__top").resolvedStyle.flexDirection);
            Object.Destroy(host);
        }

        [Test]
        public void TheMirroredLocaleIsRightToLeftAndTheAccentedOneIsLonger()
        {
            Assert.IsTrue(Strings.Use("ar-XB"));
            Assert.IsTrue(Strings.RightToLeft);
            Assert.IsTrue(Strings.Use("en-XA"));
            Assert.IsFalse(Strings.RightToLeft);
            var pseudo = UiText.PlayAgain;
            Strings.Use(Strings.Fallback);
            Assert.Greater(pseudo.Length, UiText.PlayAgain.Length * 1.25);
            StringAssert.StartsWith("[", pseudo);
        }

        /// <param name="textClass">A text-size class for the root (Settings › Text size), or null for 100%.</param>
        internal static IEnumerator Check(string locale, string? textClass = null)
        {
            Assert.IsTrue(Strings.Use(locale), "the build has the " + locale + " table");
            var problems = new List<string>();
            foreach (var screen in ScreenCases.All())
            {
                var host = new GameObject("pseudo-" + screen.Name);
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
                root.EnableInClassList("rtl", Strings.RightToLeft);
                ScreenCases.Skin(root, Hulla.Application.Settings.TableSkin.Basant);
                Assert.IsNotNull(screen.Screen, screen.Name + " is in the catalog");
                var instance = screen.Screen!.Instantiate();
                instance.style.flexGrow = 1;
                root.Add(instance);
                screen.Bind(instance);
                for (var frame = 0; frame < 4; frame++)
                {
                    yield return null;
                }

                if (textClass == null)
                {
                    problems.AddRange(Problems(root, screen.Name));
                }
                else
                {
                    // Larger text is judged against the same screen at the normal size: a name that
                    // was already cut short there is not the text size's doing.
                    var before = new HashSet<string>(Problems(root, screen.Name, cutShort: true));
                    root.AddToClassList(textClass);
                    for (var frame = 0; frame < 4; frame++)
                    {
                        yield return null;
                    }

                    foreach (var problem in Problems(root, screen.Name, cutShort: true))
                    {
                        if (!before.Contains(problem))
                        {
                            problems.Add(problem);
                        }
                    }
                }

                Snapshot(texture, locale + (textClass == null ? "" : "-" + textClass) + "-" + screen.Name);
                Object.Destroy(host);
                Object.Destroy(settings);
                texture.Release();
                Object.Destroy(texture);
            }

            Assert.IsEmpty(problems, locale + (textClass == null ? "" : " " + textClass) + ":\n" + string.Join("\n", problems));
        }

        /// <summary>Text that is clipped, runs past the screen's sides or shows a raw key.</summary>
        private static IEnumerable<string> Problems(VisualElement root, string screen, bool cutShort = false)
        {
            var bounds = root.worldBound;
            foreach (var element in root.Query<TextElement>().ToList())
            {
                var text = element.text;
                if (string.IsNullOrEmpty(text) || element.resolvedStyle.display == DisplayStyle.None ||
                    element.resolvedStyle.visibility == UnityEngine.UIElements.Visibility.Hidden || element.layout.width <= 0 || !Shown(element))
                {
                    continue;
                }

                var where = screen + " " + (string.IsNullOrEmpty(element.name) ? element.GetType().Name : "#" + element.name) + Classes(element) + " \"" + text + "\"";
                if (RawKey.IsMatch(text))
                {
                    yield return where + ": a raw key";
                    continue;
                }

                if (element.resolvedStyle.textOverflow == TextOverflow.Ellipsis)
                {
                    // A label that ends in an ellipsis is fine for a long name, but larger text must not
                    // cut short words that fitted at the normal size.
                    // Words drawn as art keep their label with transparent text (Theme/TextArt.cs).
                    if (cutShort && element.resolvedStyle.color.a > 0.01f)
                    {
                        var room = element.contentRect;
                        var oneLine = element.resolvedStyle.whiteSpace == WhiteSpace.NoWrap;
                        var size = oneLine
                            ? element.MeasureTextSize(text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined)
                            : element.MeasureTextSize(text, room.width, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined);
                        if (oneLine ? size.x > room.width + 2 : size.y > room.height + 2)
                        {
                            yield return where + ": is cut short";
                        }
                    }

                    continue;
                }

                var box = element.contentRect;
                var wraps = element.resolvedStyle.whiteSpace != WhiteSpace.NoWrap;
                var needed = wraps
                    ? element.MeasureTextSize(text, box.width, VisualElement.MeasureMode.Exactly, 0, VisualElement.MeasureMode.Undefined)
                    : element.MeasureTextSize(text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                if (!wraps && needed.x > box.width + 2)
                {
                    yield return where + $": needs {needed.x:F0}px, has {box.width:F0}px";
                }
                else if (wraps && needed.y > box.height + 2)
                {
                    yield return where + $": needs {needed.y:F0}px high, has {box.height:F0}px";
                }

                var world = element.worldBound;
                if (!InHorizontalScroller(element) && (world.xMin < bounds.xMin - 1 || world.xMax > bounds.xMax + 1))
                {
                    yield return where + ": runs off the screen";
                }
            }
        }

        /// <summary>The element's own classes and its parent's, enough to find the rule that sizes it.</summary>
        private static string Classes(VisualElement element)
        {
            var own = string.Join(".", element.GetClasses());
            var parent = element.parent == null ? "" : string.Join(".", element.parent.GetClasses());
            return " (." + own + " in ." + parent + ")";
        }

        /// <summary>Chips in a sideways scroller run past the edge by design.</summary>
        private static bool InHorizontalScroller(VisualElement element)
        {
            for (var e = element.parent; e != null; e = e.parent)
            {
                if (e is ScrollView scroll && scroll.mode != ScrollViewMode.Vertical)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Hidden ancestors are not on screen.</summary>
        private static bool Shown(VisualElement element)
        {
            for (var e = element; e != null; e = e.parent)
            {
                if (e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.opacity <= 0.01f)
                {
                    return false;
                }
            }

            return true;
        }

        private static void Snapshot(RenderTexture texture, string name)
        {
            var dir = System.Environment.GetEnvironmentVariable("HULLA_SNAPSHOT_DIR");
            if (string.IsNullOrEmpty(dir))
            {
                return;
            }

            var previous = RenderTexture.active;
            RenderTexture.active = texture;
            var pixels = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
            pixels.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
            pixels.Apply();
            RenderTexture.active = previous;
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), pixels.EncodeToPNG());
            Object.Destroy(pixels);
        }
    }
}
#endif
