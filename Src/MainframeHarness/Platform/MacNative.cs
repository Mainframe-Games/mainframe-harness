using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace MainframeHarness.Platform;

/// <summary>One menu entry: a command for the harness, a Cocoa selector sent to the responder chain, or a separator (null title).</summary>
internal sealed record MenuEntry(string? Title, string? Command = null, string Key = "", MenuMods Mods = MenuMods.Cmd, string? Selector = null)
{
    public static readonly MenuEntry Separator = new((string?)null);
}

[Flags]
internal enum MenuMods : ulong { None = 0, Shift = 1 << 17, Ctrl = 1 << 18, Option = 1 << 19, Cmd = 1 << 20 }

/// <summary>
/// The macOS menu bar and folder picker over the Objective-C runtime (no package; the editor's Trash does the same).
/// Menu clicks queue their command; the UI drains <see cref="Commands"/> once per frame on the main thread.
/// </summary>
internal static unsafe partial class MacNative
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private static nint _target;

    public static ConcurrentQueue<string> Commands { get; } = new();

    public static bool IsAvailable => OperatingSystem.IsMacOS();

    /// <summary>Replaces SDL's default menus with <paramref name="menus"/>; the first menu is the app menu.</summary>
    public static void InstallMenuBar(IReadOnlyList<(string Title, IReadOnlyList<MenuEntry> Items)> menus)
    {
        if (!IsAvailable) return;
        var app = Send(Class("NSApplication"), Sel("sharedApplication"));
        _target = CreateTarget();
        var bar = NewMenu("");
        nint windowMenu = 0, helpMenu = 0;
        foreach (var (title, items) in menus)
        {
            var menu = NewMenu(title);
            foreach (var entry in items)
                Send(menu, Sel("addItem:"), NewItem(entry));
            var top = Send(Send(Class("NSMenuItem"), Sel("alloc")), Sel("initWithTitle:action:keyEquivalent:"), Str(title), 0, Str(""));
            Send(top, Sel("setSubmenu:"), menu);
            Send(bar, Sel("addItem:"), top);
            if (title == "Window") windowMenu = menu;
            if (title == "Help") helpMenu = menu;
        }

        Send(app, Sel("setMainMenu:"), bar);
        if (windowMenu != 0) Send(app, Sel("setWindowsMenu:"), windowMenu);
        if (helpMenu != 0) Send(app, Sel("setHelpMenu:"), helpMenu);
    }

    /// <summary>A modal folder picker; null when cancelled or off macOS.</summary>
    public static string? PickFolder(string prompt, string message)
    {
        if (!IsAvailable) return null;
        var panel = Send(Class("NSOpenPanel"), Sel("openPanel"));
        SendBool(panel, Sel("setCanChooseDirectories:"), 1);
        SendBool(panel, Sel("setCanChooseFiles:"), 0);
        SendBool(panel, Sel("setAllowsMultipleSelection:"), 0);
        SendBool(panel, Sel("setCanCreateDirectories:"), 1);
        Send(panel, Sel("setPrompt:"), Str(prompt));
        Send(panel, Sel("setMessage:"), Str(message));
        if (Send(panel, Sel("runModal")) != 1) // NSModalResponseOK
            return null;
        var url = Send(Send(panel, Sel("URLs")), Sel("firstObject"));
        var path = url == 0 ? 0 : Send(url, Sel("path"));
        return path == 0 ? null : Marshal.PtrToStringUTF8(Send(path, Sel("UTF8String")));
    }

    private static nint NewMenu(string title)
    {
        var menu = Send(Send(Class("NSMenu"), Sel("alloc")), Sel("initWithTitle:"), Str(title));
        SendBool(menu, Sel("setAutoenablesItems:"), 0);
        return menu;
    }

    private static nint NewItem(MenuEntry e)
    {
        if (e.Title is null)
            return Send(Class("NSMenuItem"), Sel("separatorItem"));
        var action = e.Selector is { } s ? Sel(s) : Sel("harnessCommand:");
        var item = Send(Send(Class("NSMenuItem"), Sel("alloc")), Sel("initWithTitle:action:keyEquivalent:"), Str(e.Title), action, Str(e.Key));
        if (e.Key.Length > 0) Send(item, Sel("setKeyEquivalentModifierMask:"), (nint)e.Mods);
        if (e.Selector is null)
        {
            Send(item, Sel("setTarget:"), _target);
            Send(item, Sel("setRepresentedObject:"), Str(e.Command ?? ""));
        }

        return item;
    }

    /// <summary>An NSObject subclass whose <c>harnessCommand:</c> queues the clicked item's command.</summary>
    private static nint CreateTarget()
    {
        var cls = objc_getClass("MFHarnessMenuTarget");
        if (cls == 0)
        {
            cls = objc_allocateClassPair(Class("NSObject"), "MFHarnessMenuTarget", 0);
            class_addMethod(cls, Sel("harnessCommand:"), (nint)(delegate* unmanaged<nint, nint, nint, void>)&OnCommand, "v@:@");
            objc_registerClassPair(cls);
        }

        return Send(Send(cls, Sel("alloc")), Sel("init"));
    }

    [UnmanagedCallersOnly]
    private static void OnCommand(nint self, nint cmd, nint sender)
    {
        var obj = Send(sender, Sel("representedObject"));
        if (obj != 0 && Marshal.PtrToStringUTF8(Send(obj, Sel("UTF8String"))) is { Length: > 0 } command)
        {
            Commands.Enqueue(command);
            Core.UiWake.Request(); // a menu click is no SDL event: wake the render-on-demand loop
        }
    }

    /// <summary>
    /// The clipboard's image as PNG bytes, or null when it holds no image (a screenshot, a copied picture, a file
    /// copied in Finder). NSImage reads every flavour the pasteboard offers; NSBitmapImageRep re-encodes it as PNG.
    /// </summary>
    public static byte[]? ClipboardImagePng()
    {
        if (!IsAvailable) return null;
        var board = Send(Class("NSPasteboard"), Sel("generalPasteboard"));
        var image = Send(Send(Class("NSImage"), Sel("alloc")), Sel("initWithPasteboard:"), board);
        if (image == 0) return null;
        try
        {
            var tiff = Send(image, Sel("TIFFRepresentation"));
            var rep = tiff == 0 ? 0 : Send(Class("NSBitmapImageRep"), Sel("imageRepWithData:"), tiff);
            // 4 is NSBitmapImageFileTypePNG; no properties.
            var png = rep == 0 ? 0 : Send(rep, Sel("representationUsingType:properties:"), 4, Send(Class("NSDictionary"), Sel("dictionary")));
            var length = png == 0 ? 0 : (int)Send(png, Sel("length"));
            if (length <= 0) return null;
            var bytes = new byte[length];
            Marshal.Copy(Send(png, Sel("bytes")), bytes, 0, length);
            return bytes;
        }
        finally
        {
            Send(image, Sel("release"));
        }
    }

    private static nint Class(string name) => objc_getClass(name);

    private static nint Sel(string name) => sel_registerName(name);

    private static nint Str(string text) => SendStr(Class("NSString"), Sel("stringWithUTF8String:"), text);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint objc_getClass(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint sel_registerName(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint objc_allocateClassPair(nint superclass, string name, nint extraBytes);

    [LibraryImport(ObjC)]
    private static partial void objc_registerClassPair(nint cls);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool class_addMethod(nint cls, nint sel, nint imp, string types);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector, nint a);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector, nint a, nint b);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint Send(nint receiver, nint selector, nint a, nint b, nint c);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial void SendBool(nint receiver, nint selector, byte value);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint SendStr(nint receiver, nint selector, string text);
}
