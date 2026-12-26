// ADR-0053 / BT-01: the only place where WinRT types are allowed is this Bluetooth directory.
// CsWinRT cannot create a CCW for string[] additional-property arrays during NativeAOT until the
// array type is registered as an AOT-exposed external type; the stable Windows SDK projection
// (10.0.26100.87) supports DeviceInformation.FindAllAsync(selector, string[] properties) only
// after this assembly attribute is present (AllowUnsafeBlocks is set on WinTask.Windows).
[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(string[]))]
