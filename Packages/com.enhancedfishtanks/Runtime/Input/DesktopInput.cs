using UnityEngine;
#if ENABLE_INPUT_SYSTEM && EFT_INPUT_SYSTEM_PACKAGE
using UnityEngine.InputSystem;
#endif

namespace EnhancedFishtanks.Input
{
    /// <summary>
    /// Mouse buttons used by the desktop demo controls.
    /// </summary>
    public enum PointerButton
    {
        /// <summary>Primary (left) mouse button.</summary>
        Left,

        /// <summary>Secondary (right) mouse button.</summary>
        Right
    }

    /// <summary>
    /// Stateless mouse and keyboard queries that work with either Unity input backend.
    /// </summary>
    /// <remarks>Prefers the Input System when it is compiled in, otherwise the legacy Input Manager.</remarks>
    public static class DesktopInput
    {
        /// <summary>True when a mouse can be read with the active backend.</summary>
        public static bool HasPointer
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && EFT_INPUT_SYSTEM_PACKAGE
                return Mouse.current != null;
#elif ENABLE_LEGACY_INPUT_MANAGER
                return UnityEngine.Input.mousePresent;
#else
                return false;
#endif
            }
        }

        /// <summary>Mouse position in screen pixels (origin bottom-left).</summary>
        public static Vector2 PointerPosition
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && EFT_INPUT_SYSTEM_PACKAGE
                return Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
#elif ENABLE_LEGACY_INPUT_MANAGER
                return UnityEngine.Input.mousePosition;
#else
                return Vector2.zero;
#endif
            }
        }

        /// <summary>True during the frame in which <paramref name="button"/> went down.</summary>
        public static bool WasPressedThisFrame(PointerButton button)
        {
#if ENABLE_INPUT_SYSTEM && EFT_INPUT_SYSTEM_PACKAGE
            Mouse mouse = Mouse.current;
            return mouse != null && GetButton(mouse, button).wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return UnityEngine.Input.GetMouseButtonDown((int)button);
#else
            return false;
#endif
        }

        /// <summary>True while <paramref name="button"/> is held down.</summary>
        public static bool IsPressed(PointerButton button)
        {
#if ENABLE_INPUT_SYSTEM && EFT_INPUT_SYSTEM_PACKAGE
            Mouse mouse = Mouse.current;
            return mouse != null && GetButton(mouse, button).isPressed;
#elif ENABLE_LEGACY_INPUT_MANAGER
            return UnityEngine.Input.GetMouseButton((int)button);
#else
            return false;
#endif
        }

        /// <summary>True while either Shift key is held.</summary>
        public static bool IsShiftHeld
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && EFT_INPUT_SYSTEM_PACKAGE
                return Keyboard.current != null && Keyboard.current.shiftKey.isPressed;
#elif ENABLE_LEGACY_INPUT_MANAGER
                return UnityEngine.Input.GetKey(KeyCode.LeftShift) || UnityEngine.Input.GetKey(KeyCode.RightShift);
#else
                return false;
#endif
            }
        }

        /// <summary>
        /// True during the frame in which the letter key <paramref name="letter"/> (A–Z, either case) went down.
        /// Other characters always return false.
        /// </summary>
        public static bool WasLetterPressedThisFrame(char letter)
        {
            char upper = char.ToUpperInvariant(letter);
            if (upper < 'A' || upper > 'Z')
            {
                return false;
            }

            int offset = upper - 'A';
#if ENABLE_INPUT_SYSTEM && EFT_INPUT_SYSTEM_PACKAGE
            // Key.A … Key.Z are consecutive values in the Input System's Key enum.
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && keyboard[Key.A + offset].wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
            // KeyCode.A … KeyCode.Z are consecutive values in the legacy KeyCode enum.
            return UnityEngine.Input.GetKeyDown(KeyCode.A + offset);
#else
            return false;
#endif
        }

        /// <summary>
        /// Held arrow keys as two axes: x = right − left, y = up − down, each −1, 0 or 1.
        /// </summary>
        public static Vector2 ArrowKeyAxes
        {
            get
            {
#if ENABLE_INPUT_SYSTEM && EFT_INPUT_SYSTEM_PACKAGE
                Keyboard keyboard = Keyboard.current;
                if (keyboard == null)
                {
                    return Vector2.zero;
                }

                return new Vector2(
                    Axis(keyboard.rightArrowKey.isPressed, keyboard.leftArrowKey.isPressed),
                    Axis(keyboard.upArrowKey.isPressed, keyboard.downArrowKey.isPressed));
#elif ENABLE_LEGACY_INPUT_MANAGER
                return new Vector2(
                    Axis(UnityEngine.Input.GetKey(KeyCode.RightArrow), UnityEngine.Input.GetKey(KeyCode.LeftArrow)),
                    Axis(UnityEngine.Input.GetKey(KeyCode.UpArrow), UnityEngine.Input.GetKey(KeyCode.DownArrow)));
#else
                return Vector2.zero;
#endif
            }
        }

        /// <summary>+1 if only the positive key is held, −1 if only the negative one, else 0.</summary>
        private static float Axis(bool positive, bool negative)
        {
            return (positive ? 1f : 0f) - (negative ? 1f : 0f);
        }

#if ENABLE_INPUT_SYSTEM && EFT_INPUT_SYSTEM_PACKAGE
        private static UnityEngine.InputSystem.Controls.ButtonControl GetButton(Mouse mouse, PointerButton button)
        {
            return button == PointerButton.Left ? mouse.leftButton : mouse.rightButton;
        }
#endif
    }
}
