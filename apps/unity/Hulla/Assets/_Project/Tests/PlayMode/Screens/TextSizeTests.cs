#if UNITY_EDITOR
using System.Collections;
using Hulla.Presentation.Text;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Hulla.Screens.Tests
{
    /// <summary>
    /// Settings › Text size (GDD 27): every screen in the Basant look at 125%, 150% and 200% shows no
    /// clipped text and none running off the screen, by the same check as the pseudo-locales. Set
    /// HULLA_SNAPSHOT_DIR to also write each screen as a PNG.
    /// </summary>
    public sealed class TextSizeTests
    {
        [TearDown]
        public void TearDown() => Strings.Use(Strings.Fallback);

        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator TextAt125PercentFitsEveryScreen() => PseudoLocaleTests.Check(Strings.Fallback, "text--125");

        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator TextAt150PercentFitsEveryScreen() => PseudoLocaleTests.Check(Strings.Fallback, "text--150");

        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator TextAt200PercentFitsEveryScreen() => PseudoLocaleTests.Check(Strings.Fallback, "text--200");
    }
}
#endif
