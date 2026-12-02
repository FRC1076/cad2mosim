// SPDX-License-Identifier: GPL-3.0-or-later
// cad2mosim: make a wired Xbox Series X|S controller work in MoSim on macOS.
//
// Plugged in by USB, macOS shows this controller as VID 0x045E / PID 0x0B12, product "Controller". Its HID report
// descriptor is all vendor-defined (usage page 0xFF00): one 18-byte input report with ID 0x20 (19 bytes with the
// ID), which looks like Microsoft's GIP input packet passed through. Unity's Input System 1.7.0 only matches
// "Xbox.*Wired Controller" and "Xbox.*Wireless Controller" on macOS, so it finds no gamepad, and MoSim's
// <Gamepad> bindings never fire. This layout tells the Input System where the controls are. See docs/findings.md.
//
// Byte map of report 0x20 (byte 0 is the report ID; Unity's macOS HID state includes it, as Input System 1.7.0's
// own XboxGamepadMacOS layout shows). It follows the public GIP input format as Linux's xpad driver reads it.
// UNVERIFIED until someone presses every control in Window > Analysis > Input Debugger:
//   4: bit 2 Menu, bit 3 View, bit 4 A, bit 5 B, bit 6 X, bit 7 Y
//   5: bit 0 D-pad up, 1 down, 2 left, 3 right, 4 LB, 5 RB, 6 left stick press, 7 right stick press
//   6-7: left trigger, 8-9: right trigger (little-endian, 0 to 1023)
//   10-11: left stick X, 12-13: left stick Y, 14-15: right stick X, 16-17: right stick Y (signed 16-bit, up is +)
//
// Uses only public Input System API (Unity Companion License package); no code was copied from it.

#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Cad2Mosim
{
    [StructLayout(LayoutKind.Explicit)]
    public struct XboxWiredMacOSState : IInputStateTypeInfo
    {
        public const byte ReportId = 0x20;
        // Bytes this layout reads (0 to 17). The Input System sizes the device state to its last control, and copies
        // only that much of a longer report, so a report's 19th byte is simply dropped.
        public const int BytesRead = 18;
        public FourCC format => new FourCC('H', 'I', 'D');

        [FieldOffset(0)] public byte reportId;

        [InputControl(name = "start", layout = "Button", bit = 2, displayName = "Menu")]
        [InputControl(name = "select", layout = "Button", bit = 3, displayName = "View")]
        [InputControl(name = "buttonSouth", layout = "Button", bit = 4, displayName = "A")]
        [InputControl(name = "buttonEast", layout = "Button", bit = 5, displayName = "B")]
        [InputControl(name = "buttonWest", layout = "Button", bit = 6, displayName = "X")]
        [InputControl(name = "buttonNorth", layout = "Button", bit = 7, displayName = "Y")]
        [FieldOffset(4)] public byte buttons1;

        [InputControl(name = "dpad", layout = "Dpad", sizeInBits = 4, bit = 0)]
        [InputControl(name = "dpad/up", bit = 0)]
        [InputControl(name = "dpad/down", bit = 1)]
        [InputControl(name = "dpad/left", bit = 2)]
        [InputControl(name = "dpad/right", bit = 3)]
        [InputControl(name = "leftShoulder", layout = "Button", bit = 4, displayName = "LB")]
        [InputControl(name = "rightShoulder", layout = "Button", bit = 5, displayName = "RB")]
        [InputControl(name = "leftStickPress", layout = "Button", bit = 6)]
        [InputControl(name = "rightStickPress", layout = "Button", bit = 7)]
        [FieldOffset(5)] public byte buttons2;

        [InputControl(name = "leftTrigger", layout = "Button", format = "BIT", sizeInBits = 10)]
        [FieldOffset(6)] public ushort leftTrigger;
        [InputControl(name = "rightTrigger", layout = "Button", format = "BIT", sizeInBits = 10)]
        [FieldOffset(8)] public ushort rightTrigger;

        [InputControl(name = "leftStick", layout = "Stick", format = "VC2S")]
        [InputControl(name = "leftStick/x", offset = 0, format = "SHRT")]
        [InputControl(name = "leftStick/y", offset = 2, format = "SHRT")]
        [FieldOffset(10)] public short leftStickX;
        [FieldOffset(12)] public short leftStickY;

        [InputControl(name = "rightStick", layout = "Stick", format = "VC2S")]
        [InputControl(name = "rightStick/x", offset = 0, format = "SHRT")]
        [InputControl(name = "rightStick/y", offset = 2, format = "SHRT")]
        [FieldOffset(14)] public short rightStickX;
        [FieldOffset(16)] public short rightStickY;
    }

    /// <summary>A wired Xbox Series X|S controller on macOS, read from its report 0x20.</summary>
    [InputControlLayout(stateType = typeof(XboxWiredMacOSState), displayName = "Xbox Controller (wired, macOS, cad2mosim)")]
#if UNITY_EDITOR
    [InitializeOnLoad]
#endif
    public class XboxWiredMacOSGamepad : Gamepad, IInputStateCallbackReceiver
    {
        const int VendorMicrosoft = 0x045E;
        const int ProductXboxSeries = 0x0B12;

        static XboxWiredMacOSGamepad() => Register();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            InputSystem.RegisterLayout<XboxWiredMacOSGamepad>(
                matches: new InputDeviceMatcher()
                    .WithInterface("HID")
                    .WithCapability("vendorId", VendorMicrosoft)
                    .WithCapability("productId", ProductXboxSeries));
        }

        protected override void FinishSetup()
        {
            base.FinishSetup();
            Debug.Log("cad2mosim: wired Xbox controller found; using the cad2mosim layout. " +
                      "If a button does the wrong thing, check it in Window > Analysis > Input Debugger.");
        }

        // The controller also sends other reports (for example ID 0x07). Writing those into our state would scramble
        // the buttons, so only report 0x20 is applied.
        public unsafe void OnStateEvent(InputEventPtr eventPtr)
        {
            if (eventPtr.type != StateEvent.Type) return;
            var stateEvent = StateEvent.From(eventPtr);
            if (stateEvent->stateFormat != new FourCC('H', 'I', 'D')) return;
            if (stateEvent->stateSizeInBytes < XboxWiredMacOSState.BytesRead) return;
            if (((byte*)stateEvent->state)[0] != XboxWiredMacOSState.ReportId) return;
            InputState.Change(this, eventPtr);
        }

        public void OnNextUpdate() { }

        public bool GetStateOffsetForEvent(InputControl control, InputEventPtr eventPtr, ref uint offset) => false;
    }
}
#endif
