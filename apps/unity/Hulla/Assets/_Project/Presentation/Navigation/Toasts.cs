using System;

namespace Hulla.Presentation.Navigation
{
    /// <summary>
    /// The one small message the app shows (owner, 2 Dec): the notice card at the top of the screen, the
    /// same one that says a room no longer exists. Screens hand their short notes here instead of drawing
    /// pills of their own; the shell decides how the card looks and how long it stays.
    /// </summary>
    public static class Toasts
    {
        /// <summary>How long a note stays up, in seconds.</summary>
        public const float Seconds = 4f;

        /// <summary>Shows a note for a while; set by the app when it starts.</summary>
        public static Action<string, BannerTone, float>? Sink { get; set; }

        /// <summary>Keeps a note up until it is replaced or cleared with null; set by the app when it starts.</summary>
        public static Action<string?>? HoldSink { get; set; }

        /// <summary>The last note shown, for tests.</summary>
        public static string Last { get; private set; } = "";

        /// <summary>The note being held, empty when none, for tests.</summary>
        public static string Held { get; private set; } = "";

        public static void Show(string? text, BannerTone tone = BannerTone.Normal, float seconds = Seconds)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            Last = text!;
            Sink?.Invoke(text!, tone, seconds);
        }

        /// <summary>A note that stays while something lasts ("Sara is choosing the rung"); null or empty clears it.</summary>
        public static void Hold(string? text)
        {
            var next = text ?? "";
            if (next == Held)
            {
                return;
            }

            Held = next;
            HoldSink?.Invoke(next.Length == 0 ? null : next);
        }
    }
}
