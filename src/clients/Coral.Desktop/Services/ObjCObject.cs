using System.Runtime.InteropServices;

namespace Coral.Desktop.Services;

/// <summary>
/// An Objective-C object or class of macOS, and the messages Coral sends to it. A message is written as Apple's
/// documentation names it, with its colons: <c>window.Call("toggleFullScreen:", ObjCObject.Nil)</c>. A message to
/// <see cref="Nil"/> does nothing and answers nil or 0, as in Objective-C. Only on macOS, on the UI (main) thread, whose
/// run loop releases what a message returns.
/// </summary>
internal readonly partial record struct ObjCObject(IntPtr Handle)
{
    public static ObjCObject Nil => default;

    public bool IsNil => Handle == IntPtr.Zero;

    public static ObjCObject Class(string name) => new(objc_getClass(name));

    /// <summary>An NSString.</summary>
    public static ObjCObject Text(string text) =>
        new(SendText(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), text));

    // MARK: Messages that answer with an object or a number

    public ObjCObject Get(string message) => new(Send(Handle, sel_registerName(message)));
    public ObjCObject Get(string message, int index) => new(SendInteger(Handle, sel_registerName(message), index));
    public long GetNumber(string message) => Send(Handle, sel_registerName(message));

    // MARK: Messages whose answer doesn't matter

    public void Call(string message) => Send(Handle, sel_registerName(message));
    public void Call(string message, int argument) => SendInteger(Handle, sel_registerName(message), argument);
    public void Call(string message, ObjCObject argument) => SendObject(Handle, sel_registerName(message), argument.Handle);
    public void Call(string message, bool argument) => SendBool(Handle, sel_registerName(message), argument);
    public void Call(string message, ObjCObject first, ObjCObject second) => SendObjects(Handle, sel_registerName(message), first.Handle, second.Handle);
    public void Call(string message, bool first, ObjCObject second) => SendBoolAndObject(Handle, sel_registerName(message), first, second.Handle);
    public void Call(string message, ObjCObject first, int second) => SendObjectAndInteger(Handle, sel_registerName(message), first.Handle, second);

    // MARK: The runtime (objc/runtime.h, objc/message.h). objc_msgSend takes the arguments of the message it sends, so it
    // is imported once for each list of arguments. NSInteger is nint, and BOOL is one byte.

    private const string Runtime = "/usr/lib/libobjc.A.dylib";

    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr objc_getClass(string name);

    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr sel_registerName(string name);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial IntPtr SendInteger(IntPtr receiver, IntPtr selector, nint argument);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr SendText(IntPtr receiver, IntPtr selector, string argument);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial void SendObject(IntPtr receiver, IntPtr selector, IntPtr argument);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial void SendBool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.U1)] bool argument);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial void SendObjects(IntPtr receiver, IntPtr selector, IntPtr first, IntPtr second);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial void SendBoolAndObject(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.U1)] bool first, IntPtr second);

    [LibraryImport(Runtime, EntryPoint = "objc_msgSend")]
    private static partial void SendObjectAndInteger(IntPtr receiver, IntPtr selector, IntPtr first, nint second);
}
