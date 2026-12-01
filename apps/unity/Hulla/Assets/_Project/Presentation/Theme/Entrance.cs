using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Theme
{
    /// <summary>
    /// Short entrances for results and other moments (playtest, 1 Dec: the game-over screens appeared all
    /// at once). Each element starts hidden and offset, then eases into place after its delay. Under
    /// reduce motion nothing moves: the element simply shows.
    /// </summary>
    public static class Entrance
    {
        public enum Kind
        {
            /// <summary>Grows from a little smaller with a small overshoot.</summary>
            Pop,

            /// <summary>Rises from below.</summary>
            Rise,

            /// <summary>Slides in from the left.</summary>
            FromLeft,

            /// <summary>Slides in from the right.</summary>
            FromRight,

            /// <summary>Lands from large, like a stamp.</summary>
            Slam,
        }

        public const int DurationMs = 320;

        public static void Play(VisualElement element, Kind kind, int delayMs, bool reduceMotion)
        {
            element.style.transitionProperty = new StyleList<StylePropertyName>(StyleKeyword.Null);
            if (reduceMotion)
            {
                element.style.opacity = StyleKeyword.Null;
                element.style.translate = StyleKeyword.Null;
                element.style.scale = StyleKeyword.Null;
                return;
            }

            element.style.opacity = 0f;
            switch (kind)
            {
                case Kind.Pop:
                    element.style.scale = new Scale(new Vector2(0.82f, 0.82f));
                    break;
                case Kind.Rise:
                    element.style.translate = new Translate(0, 60f);
                    break;
                case Kind.FromLeft:
                    element.style.translate = new Translate(-140f, 0);
                    break;
                case Kind.FromRight:
                    element.style.translate = new Translate(140f, 0);
                    break;
                case Kind.Slam:
                    element.style.scale = new Scale(new Vector2(1.8f, 1.8f));
                    break;
            }

            element.schedule.Execute(() =>
            {
                element.style.transitionProperty = new List<StylePropertyName> { "opacity", "scale", "translate" };
                element.style.transitionDuration = new List<TimeValue> { new TimeValue(DurationMs * 0.6f, TimeUnit.Millisecond), new TimeValue(DurationMs, TimeUnit.Millisecond), new TimeValue(DurationMs, TimeUnit.Millisecond) };
                var ease = kind == Kind.Slam ? EasingMode.EaseOutCubic : EasingMode.EaseOutBack;
                element.style.transitionTimingFunction = new List<EasingFunction> { new EasingFunction(EasingMode.EaseOut), new EasingFunction(ease), new EasingFunction(ease) };
                element.style.opacity = 1f;
                element.style.scale = new Scale(Vector2.one);
                element.style.translate = new Translate(0, 0);
            }).StartingIn(delayMs + 16);
        }

        /// <summary>A number that counts up from zero to <paramref name="target"/>, after a delay.</summary>
        public static void Count(Label label, long target, string format, int delayMs, bool reduceMotion)
        {
            if (reduceMotion || target <= 0)
            {
                label.text = string.Format(format, target);
                return;
            }

            label.text = string.Format(format, 0);
            const int steps = 12;
            for (var i = 1; i <= steps; i++)
            {
                var value = (long)Mathf.Round(target * (i / (float)steps));
                label.schedule.Execute(() => label.text = string.Format(format, value)).StartingIn(delayMs + i * 40);
            }
        }
    }
}
