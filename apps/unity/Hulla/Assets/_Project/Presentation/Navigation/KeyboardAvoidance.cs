using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Navigation
{
    /// <summary>
    /// Keeps the field being typed in above the on-screen keyboard: the current screen slides up by
    /// just enough, and back down when the keyboard closes.
    /// </summary>
    public static class KeyboardAvoidance
    {
        /// <summary>Space left between the field and the keyboard, in panel units.</summary>
        public const float Margin = 16f;

        /// <summary>Used when the platform reports no keyboard height.</summary>
        public const float FallbackShare = 0.42f;

        /// <returns>How far to move the screen up, in panel units; 0 when the field is already clear.</returns>
        public static float Shift(float fieldBottom, float panelHeight, float keyboardHeight)
        {
            if (keyboardHeight <= 0f)
            {
                return 0f;
            }

            var visibleBottom = panelHeight - keyboardHeight - Margin;
            return Mathf.Max(0f, fieldBottom - visibleBottom);
        }

        /// <summary>The keyboard's height in panel units, or 0 when it is closed.</summary>
        public static float KeyboardHeight(float panelHeight)
        {
            if (!TouchScreenKeyboard.isSupported || !TouchScreenKeyboard.visible || Screen.height <= 0)
            {
                return 0f;
            }

            var pixels = TouchScreenKeyboard.area.height;
            var share = pixels > 0f ? pixels / Screen.height : FallbackShare;
            return share * panelHeight;
        }

        /// <summary>Class for controls a tap on which keeps the keyboard up (a chat's Send).</summary>
        public const string KeepsKeyboard = "keeps-keyboard";

        // The keyboard last opened for a field. A field forgets its keyboard once it loses focus, and a tap
        // elsewhere takes focus before any handler runs, so the shell keeps hold of it to close it later.
        private static TouchScreenKeyboard? _open;

        /// <summary>Remembers the keyboard of the focused field; called every frame by the shell.</summary>
        public static void Track(VisualElement root)
        {
            if (FocusedField(root)?.touchScreenKeyboard is { } keyboard)
            {
                _open = keyboard;
            }
        }

        /// <summary>
        /// Puts the keyboard away for <paramref name="field"/>: taking focus away is not enough on a phone,
        /// whose keyboard stays up until it is closed itself (owner, 2 Dec: Phrases and Emotes kept it up).
        /// </summary>
        public static void Dismiss(TextField? field)
        {
            if (field != null)
            {
                var keyboard = field.touchScreenKeyboard;
                field.Blur();
                if (keyboard != null)
                {
                    keyboard.active = false;
                }
            }

            CloseTracked();
        }

        /// <summary>Unfocuses whatever field is being typed in and closes the keyboard.</summary>
        public static void Close(VisualElement root)
        {
            Dismiss(FocusedField(root));
        }

        /// <summary>
        /// True when a press on <paramref name="target"/> should put the keyboard away (phone check, 2 Dec:
        /// a tap outside the Join code field left the keyboard up and the sheet dropped behind it): anything
        /// but a text field itself or a control that keeps the keyboard.
        /// </summary>
        public static bool ClosesKeyboard(VisualElement? target)
        {
            for (var e = target; e != null; e = e.parent)
            {
                if (e is TextField || e.ClassListContains(KeepsKeyboard))
                {
                    return false;
                }
            }

            return true;
        }

        private static void CloseTracked()
        {
            if (_open != null)
            {
                _open.active = false;
                _open = null;
            }
        }

        private static TextField? FocusedField(VisualElement root)
        {
            for (var e = root.focusController?.focusedElement as VisualElement; e != null; e = e.parent)
            {
                if (e is TextField field)
                {
                    return field;
                }
            }

            return null;
        }

        /// <summary>Moves <paramref name="screen"/> so a focused text field inside it stays visible.</summary>
        public static void Apply(VisualElement root, VisualElement? screen)
        {
            if (screen == null)
            {
                return;
            }

            var panelHeight = root.worldBound.height;
            var keyboard = KeyboardHeight(panelHeight);
            var shift = 0f;
            var current = screen.resolvedStyle.translate.y;
            if (keyboard > 0f && root.focusController?.focusedElement is VisualElement focused && screen.Contains(focused) && IsTextInput(focused))
            {
                // The field's position without the current shift.
                shift = Shift(focused.worldBound.yMax - current, panelHeight, keyboard);
            }
            else if (keyboard > 0f && current < 0f)
            {
                // The keyboard is still up but focus blinked away (a tap on Send): stay lifted until it closes.
                shift = -current;
            }

            if (!Mathf.Approximately(screen.resolvedStyle.translate.y, -shift))
            {
                screen.style.translate = new Translate(0, -shift);
            }
        }

        private static bool IsTextInput(VisualElement element)
        {
            for (var e = element; e != null; e = e.parent)
            {
                if (e is TextField)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
