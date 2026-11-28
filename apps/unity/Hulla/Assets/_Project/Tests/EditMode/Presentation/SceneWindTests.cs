using Hulla.Application.Settings;
using Hulla.Presentation.Theme;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Tests
{
    public sealed class SceneWindTests
    {
        [Test]
        public void AKiteMovesSlowlyAndItsPatchEdgeStaysPut()
        {
            foreach (var kite in SceneWind.Kites)
            {
                var most = 0f;
                for (var t = 0f; t < 30f; t += 0.25f)
                {
                    most = Mathf.Max(most, SceneWind.KiteOffset(kite, kite.Centre, t).magnitude);
                    Assert.AreEqual(Vector2.zero, SceneWind.KiteOffset(kite, kite.Centre + new Vector2(kite.Reach, 0f), t), "the rim of the patch never moves");
                    Assert.AreEqual(Vector2.zero, SceneWind.KiteOffset(kite, kite.Centre + new Vector2(0f, -kite.Reach * 1.2f), t));
                }

                Assert.Greater(most, 6f, "the kite visibly drifts");
                Assert.Less(most, 0.12f * kite.Reach, "but stays near its string");
                var step = SceneWind.KiteOffset(kite, kite.Centre, 1f) - SceneWind.KiteOffset(kite, kite.Centre, 1f + 1f / 30f);
                Assert.Less(step.magnitude, 1.5f, "slowly: well under two scene pixels a frame");
            }
        }

        [Test]
        public void FlagsFlutterBelowTheirStringAndTheStringItselfIsStill()
        {
            foreach (var bunting in SceneWind.Buntings)
            {
                var a = bunting.Line[0];
                var b = bunting.Line[1];
                var onString = Vector2.Lerp(a, b, 0.5f);
                var tip = onString + new Vector2(0f, bunting.Drop);
                var most = 0f;
                for (var t = 0f; t < 20f; t += 0.1f)
                {
                    Assert.AreEqual(Vector2.zero, SceneWind.BuntingOffset(bunting, onString, t), "the string is still");
                    Assert.AreEqual(Vector2.zero, SceneWind.BuntingOffset(bunting, onString + new Vector2(0f, -20f), t), "nothing above it moves");
                    Assert.AreEqual(Vector2.zero, SceneWind.BuntingOffset(bunting, onString + new Vector2(0f, bunting.Drop * 1.6f), t), "nor what lies below the flags");
                    Assert.AreEqual(Vector2.zero, SceneWind.BuntingOffset(bunting, new Vector2(a.x, a.y + bunting.Drop * 0.5f), t), "the tied end is still");
                    most = Mathf.Max(most, SceneWind.BuntingOffset(bunting, tip, t).magnitude);
                }

                Assert.Greater(most, 3f, "the tips flutter");
                Assert.Less(most, 0.3f * bunting.Drop, "a bit of wind, not a storm");
            }
        }

        [Test]
        public void TheWindIsOnTheFestivalSceneOnlyAndNeverUnderReduceMotion()
        {
            var root = new VisualElement();
            root.Add(new VisualElement());
            SceneWind.Set(root, BackdropKind.Festival, TableSkin.Basant, false);
            var wind = root.Q<SceneWind>(SceneWind.ElementName);
            Assert.IsNotNull(wind);
            Assert.AreEqual(0, root.IndexOf(wind), "behind everything else");
            Assert.AreEqual(PickingMode.Ignore, wind.pickingMode, "it never takes a touch");
            Assert.IsTrue(wind.Animated);
            SceneWind.Set(root, BackdropKind.Festival, TableSkin.Basant, false);
            Assert.AreEqual(1, root.Query<SceneWind>().ToList().Count, "one layer however often it is set");

            root.AddToClassList(ThemeClasses.Skinned);
            Backdrop.Set(root, BackdropKind.Calm);
            Assert.AreEqual(DisplayStyle.None, wind.style.display.value, "a game's page shows the calm sky");
            Backdrop.Set(root, BackdropKind.Festival);
            Assert.AreEqual(DisplayStyle.Flex, wind.style.display.value);

            SceneWind.Set(root, BackdropKind.Festival, TableSkin.Basant, true);
            Assert.IsNull(root.Q<SceneWind>(SceneWind.ElementName), "reduce motion keeps the still picture");
            SceneWind.Set(root, BackdropKind.Festival, TableSkin.Basant, false);
            SceneWind.Set(root, BackdropKind.Calm, TableSkin.Basant, false);
            Assert.IsNull(root.Q<SceneWind>(SceneWind.ElementName));
        }
    }
}
