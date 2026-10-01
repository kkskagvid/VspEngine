#pragma once

#include <cstdint>

namespace Vsp
{
	// Keyboard key identifiers. The numeric values mirror the Win32 virtual-key
	// codes, so the key events produced by the window map onto this enum 1:1.
	// The C# side (VspEngine/KeyCode.cs) mirrors these exact values.
	//
	// Modifiers appear TWICE on purpose: once as the generic key the VK set names
	// (Shift, Control, Alt) and once per SIDE (LeftShift/RightShift, ...). Windows
	// reports a modifier press with the generic code and distinguishes the side
	// through the scan code, so the platform window resolves it to the specific
	// code below (see Platforms/Windows/WindowsWindow.cpp) and InputManager keeps
	// both readings true at once: pressing LeftShift sets LeftShift AND Shift.
	enum class KeyCode : int32
	{
		None = 0x00,
		Backspace = 0x08,
		Tab = 0x09,
		Enter = 0x0D,
		Shift = 0x10,
		Control = 0x11,
		Alt = 0x12,
		Pause = 0x13,
		CapsLock = 0x14,
		Escape = 0x1B,
		Space = 0x20,
		PageUp = 0x21,
		PageDown = 0x22,
		End = 0x23,
		Home = 0x24,
		LeftArrow = 0x25,
		UpArrow = 0x26,
		RightArrow = 0x27,
		DownArrow = 0x28,
		Insert = 0x2D,
		Delete = 0x2E,
		Key0 = 0x30,
		Key1 = 0x31,
		Key2 = 0x32,
		Key3 = 0x33,
		Key4 = 0x34,
		Key5 = 0x35,
		Key6 = 0x36,
		Key7 = 0x37,
		Key8 = 0x38,
		Key9 = 0x39,
		A = 0x41,
		B = 0x42,
		C = 0x43,
		D = 0x44,
		E = 0x45,
		F = 0x46,
		G = 0x47,
		H = 0x48,
		I = 0x49,
		J = 0x4A,
		K = 0x4B,
		L = 0x4C,
		M = 0x4D,
		N = 0x4E,
		O = 0x4F,
		P = 0x50,
		Q = 0x51,
		R = 0x52,
		S = 0x53,
		T = 0x54,
		U = 0x55,
		V = 0x56,
		W = 0x57,
		X = 0x58,
		Y = 0x59,
		Z = 0x5A,
		NumPad0 = 0x60,
		NumPad1 = 0x61,
		NumPad2 = 0x62,
		NumPad3 = 0x63,
		NumPad4 = 0x64,
		NumPad5 = 0x65,
		NumPad6 = 0x66,
		NumPad7 = 0x67,
		NumPad8 = 0x68,
		NumPad9 = 0x69,
		NumPadMultiply = 0x6A,
		NumPadAdd = 0x6B,
		NumPadSubtract = 0x6D,
		NumPadDecimal = 0x6E,
		NumPadDivide = 0x6F,
		F1 = 0x70,
		F2 = 0x71,
		F3 = 0x72,
		F4 = 0x73,
		F5 = 0x74,
		F6 = 0x75,
		F7 = 0x76,
		F8 = 0x77,
		F9 = 0x78,
		F10 = 0x79,
		F11 = 0x7A,
		F12 = 0x7B,
		LeftWindows = 0x5B,
		RightWindows = 0x5C,
		LeftShift = 0xA0,
		RightShift = 0xA1,
		LeftControl = 0xA2,
		RightControl = 0xA3,
		LeftAlt = 0xA4,
		RightAlt = 0xA5,
	};

	// -------------------------------------------------------------------------
	// InputModifier
	// -------------------------------------------------------------------------
	// The modifier keys a caller asks about, without having to know that a shift
	// is reported as a generic key, a left one or a right one. Every query is
	// answered from the key state of THIS frame:
	//
	//   Shift  is down while EITHER shift is down (and the same for Control, Alt
	//          and the platform key), so "is shift held" cannot be broken by a
	//          keyboard that reports only the specific keys - or only the generic
	//          one;
	//   LeftShift is down only while THAT key is down, which is what a game that
	//          wants two different bindings on one modifier needs.
	// -------------------------------------------------------------------------
	enum class InputModifier : uint32
	{
		Shift = 0,
		Control = 1,
		Alt = 2,
		Super = 3,
		LeftShift = 4,
		RightShift = 5,
		LeftControl = 6,
		RightControl = 7,
		LeftAlt = 8,
		RightAlt = 9,
		LeftSuper = 10,
		RightSuper = 11,
	};
}
