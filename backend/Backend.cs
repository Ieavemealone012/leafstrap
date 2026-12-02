// SPDX-FileCopyrightText: 2026 Froststrap
//
// SPDX-License-Identifier: MPL-2.0

// Big ass file with all mappings
// Licence: MPL-2.0

using System.Runtime.InteropServices;

namespace Froststrap.Backend;

/// A Virtual Display mechanism for macOS
internal partial class InternalVirtualDisplay
{
    [LibraryImport(
        "virtualdisplay",
        EntryPoint = "start_display"
    )]
    public static partial int Start();
    [LibraryImport(
        "virtualdisplay",
        EntryPoint = "end_display"
    )]
    public static partial int End();
}

/// A Virtual Display mechanism for macOS
public class VirtualDisplay
{
    /// Wrapper around starting the virtual display
    public static void Start()
    {
        var result = InternalVirtualDisplay.Start();

        Console.WriteLine($"Virtual display started: {result}");
    }

    /// Instructs the Swift ABI to shut up the NSApplication worker thread
    public static void End()
    {
        InternalVirtualDisplay.End();
    }
}

/// A native notifier
internal partial class InternalNativeNotify
{
    [LibraryImport(
        "rbackend",
        EntryPoint = "send_notification_message"
    )]
    public static partial int SendMessage(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string title,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string description,
        int duration
    );
    [LibraryImport(
        "rbackend",
        EntryPoint = "set_application"
    )]
    public static partial int SetApplication(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string bundleIdentifier
    );
    [LibraryImport(
        "rbackend",
        EntryPoint = "request_notificaiton_permission"
    )]
    public static partial int RequestPermission();    
}

public enum NativeBackendStatus
{
    Uninitialized,
    Available,
    Unavailable,
    Incompatible
}

/// A native notifier. Notification support is optional and must never prevent
/// the application from starting when its platform library is unavailable.
public static class NativeNotify
{
    private static readonly object StatusLock = new();
    private static NativeBackendStatus _status = NativeBackendStatus.Uninitialized;
    private static Exception? _lastError;

    public static NativeBackendStatus Status
    {
        get
        {
            lock (StatusLock)
                return _status;
        }
    }

    public static Exception? LastError
    {
        get
        {
            lock (StatusLock)
                return _lastError;
        }
    }

    public static bool TryInitialize(out Exception? error)
    {
        lock (StatusLock)
        {
            if (_status == NativeBackendStatus.Available)
            {
                error = null;
                return true;
            }

            if (_status is NativeBackendStatus.Unavailable or NativeBackendStatus.Incompatible)
            {
                error = _lastError;
                return false;
            }

            try
            {
                InternalNativeNotify.RequestPermission();
                InternalNativeNotify.SetApplication("io.github.ieavemealone012.leafstrap");
                _status = NativeBackendStatus.Available;
                _lastError = null;
                error = null;
                return true;
            }
            catch (DllNotFoundException ex)
            {
                return SetFailure(NativeBackendStatus.Unavailable, ex, out error);
            }
            catch (EntryPointNotFoundException ex)
            {
                return SetFailure(NativeBackendStatus.Incompatible, ex, out error);
            }
            catch (BadImageFormatException ex)
            {
                return SetFailure(NativeBackendStatus.Incompatible, ex, out error);
            }
        }
    }

    public static void InitRing()
    {
        TryInitialize(out _);
    }

    public static void SendMessage(
        string title,
        string description,
        int duration = 5
    )
    {
        if (Status != NativeBackendStatus.Available)
            return;

        Task.Run(() =>
        {
            try
            {
                InternalNativeNotify.SendMessage(title, description, duration);
            }
            catch (DllNotFoundException ex)
            {
                RecordFailure(NativeBackendStatus.Unavailable, ex);
            }
            catch (EntryPointNotFoundException ex)
            {
                RecordFailure(NativeBackendStatus.Incompatible, ex);
            }
            catch (BadImageFormatException ex)
            {
                RecordFailure(NativeBackendStatus.Incompatible, ex);
            }
        });
    }

    private static bool SetFailure(
        NativeBackendStatus status,
        Exception exception,
        out Exception? error)
    {
        _status = status;
        _lastError = exception;
        error = exception;
        return false;
    }

    private static void RecordFailure(NativeBackendStatus status, Exception exception)
    {
        lock (StatusLock)
        {
            _status = status;
            _lastError = exception;
        }
    }
}
