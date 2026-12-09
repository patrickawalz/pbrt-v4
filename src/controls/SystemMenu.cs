// (not in pbrt-v4) SystemMenu.cs
//
// Items put at the top of the system menu of a window (the menu of its icon, and of its title bar when it is pressed with the right
// button), written in XAML as the items of a menu are:
//
//     <controls:SystemMenu x:Name="systemMenu" Visibility="Collapsed">
//         <controls:SystemMenuItem Header="_File">
//             <controls:SystemMenuItem Header="_Open..." Click="OnOpen"/>
//         </controls:SystemMenuItem>
//     </controls:SystemMenu>
//
// The menu of the system itself is changed (GetSystemMenu, InsertMenu, the window procedure of the window is hooked to take the
// commands and to bring the checks of the items up to date before a menu is shown), so what is shown is the menu of Windows, with the
// items of the window above its own (Restore, Move, Size, Minimize, Maximize, Close).
//
// Every item of the menu, ours and the system's, is then drawn by this (MF_OWNERDRAW: the window is asked the size of each item,
// WM_MEASUREITEM, and to draw it, WM_DRAWITEM), so the items are taller and roomier than the system's, have the font and the blue
// of the rest of the window, and can have icons (the outline of a path, as the icons of the toolbar are, in a box of 24 by 24). Each
// item is drawn by WPF into a bitmap with alpha that is blended onto the menu. Where the system has acrylic (Windows 11 22H2 and
// later) the window of each menu is given the acrylic backdrop of the system, and the items are drawn over it with nothing behind
// them.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace controls
{
    // SystemMenuItem Definition: an item of the system menu, or one of its menus (an item that has items), or a separator
    [ContentProperty("Items")]
    public class SystemMenuItem
    {
        // SystemMenuItem Public Methods
        // The text, where an underscore is before the letter that is pressed with Alt to choose it
        public string Header { get; set; }

        public object Tag { get; set; }

        // The icon: the data of a path in a box of 24 by 24, drawn as an outline (as the icons of the toolbar are)
        public string IconData { get; set; }

        // The colour of the icon (as #RRGGBB), where it is not the colour of the text
        public string IconColor { get; set; }

        public bool IsSeparator { get; set; }

        public bool IsCheckable { get; set; }

        public bool IsChecked { get; set; }

        public bool IsEnabled { get; set; } = true;

        // Whether the item is shown: one that is not takes no room in the menu, is not drawn and cannot be chosen
        public bool IsVisible { get; set; } = true;

        public List<SystemMenuItem> Items { get; } = new List<SystemMenuItem>();

        // Raised when the item is chosen (after a checkable item has changed)
        public event RoutedEventHandler Click;

        // Raised before the items of a menu are shown, to bring their checks and states up to date
        public event RoutedEventHandler Opening;

        internal void RaiseClick()
        {
            if (Click != null)
            {
                Click(this, new RoutedEventArgs());
            }
        }

        internal void RaiseOpening()
        {
            if (Opening != null)
            {
                Opening(this, new RoutedEventArgs());
            }
        }

        internal int Command;
        internal IntPtr Handle;
    }

    // SystemMenu Definition
    [ContentProperty("Items")]
    public sealed class SystemMenu : FrameworkElement
    {
        // SystemMenu Public Methods
        public List<SystemMenuItem> Items { get; } = new List<SystemMenuItem>();

        // Puts the items at the top of the system menu of the window; the window has a handle (call it from OnSourceInitialized)
        public void Attach(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            mainWindow = hwnd;
            HwndSource source = HwndSource.FromHwnd(hwnd);
            IntPtr menu = GetSystemMenu(hwnd, false);
            if (menu == IntPtr.Zero || source == null)
            {
                return;
            }
            window.Dispatcher.VerifyAccess();
            DpiScale dpi = VisualTreeHelper.GetDpi(window);
            scale = dpi.DpiScaleX;
            pixelsPerDip = dpi.PixelsPerDip;
            glass = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
            // The items of the system are taken out and put in again below the ones of the window, with the same commands and texts (the
            // system keeps their state by command), so that every item of the menu is one that is made here and has the one size
            List<SystemItem> system = TakeSystemItems(menu);
            uint position = 0;
            foreach (SystemMenuItem item in Items)
            {
                Insert(menu, position, item);
                ++position;
            }
            InsertMenu(menu, position, MF_BYPOSITION | MF_SEPARATOR, UIntPtr.Zero, null);
            ++position;
            foreach (SystemItem item in system)
            {
                if (item.Separator)
                {
                    InsertMenu(menu, position, MF_BYPOSITION | MF_SEPARATOR, UIntPtr.Zero, null);
                }
                else
                {
                    InsertMenu(menu, position, MF_BYPOSITION | MF_STRING | (item.Grayed ? MF_GRAYED : 0), (UIntPtr)item.Command, item.Text);
                }
                if (item.Default)
                {
                    SetMenuDefaultItem(menu, item.Command, 0);
                }
                ++position;
            }
            // (a little room at the top and the bottom of every menu, as a separator that is not drawn, so that the highlight of the
            // first and the last items is inside the menu)
            AddSpacers(menu);
            foreach (IntPtr popup in new List<IntPtr>(popups.Keys))
            {
                AddSpacers(popup);
            }
            MakeOwnerDrawn(menu);
            source.AddHook(OnMessage);
            if (glass)
            {
                // The windows of the menus are made by the system, so the messages of the thread are watched: the first message of such a
                // window (before it is shown, and before it is drawn) is when it is given the backdrop and the corners
                messageHookProcedure = OnThreadMessage;
                messageHook = SetWindowsHookEx(WH_CALLWNDPROC, messageHookProcedure, IntPtr.Zero, GetCurrentThreadId());
                // (the loop of a menu gives the keys it is sent to this hook before it takes them)
                keyHookProcedure = OnMenuKey;
                keyHook = SetWindowsHookEx(WH_MSGFILTER, keyHookProcedure, IntPtr.Zero, GetCurrentThreadId());
            }
        }

        // The class of the windows of menus has the shadow of the system (CS_DROPSHADOW), which is a window of its own that is cut to the
        // window of the menu as it is when it is shown: over the backdrop it is a plain dark box, with square corners, that stays a moment
        // after the menu has gone. Without it the menu has the shadow of the window manager, which follows its corners.
        private static void RemoveShadow(IntPtr window)
        {
            const int GCL_STYLE = -26;
            const long CS_DROPSHADOW = 0x00020000;
            if (IntPtr.Size == 8)
            {
                long style = GetClassLongPtr64(window, GCL_STYLE).ToInt64();
                if ((style & CS_DROPSHADOW) != 0)
                {
                    SetClassLongPtr64(window, GCL_STYLE, new IntPtr(style & ~CS_DROPSHADOW));
                }
            }
            else
            {
                int style = (int)GetClassLong32(window, GCL_STYLE);
                if ((style & CS_DROPSHADOW) != 0)
                {
                    SetClassLong32(window, GCL_STYLE, (uint)(style & ~(int)CS_DROPSHADOW));
                }
            }
        }

        // The click on an item is taken here, and not left to the system: the system fades out the item that is chosen, in a window of its
        // own that is made from the menu with the alpha of what was drawn ignored, and with the backdrop of the menu that is a black box with
        // square corners (found as well with other programs that give menus an acrylic backdrop). The menu is ended as the button is let
        // go, and the command is posted as the system would have posted it, with no fade
        private void Subclass(IntPtr window)
        {
            if (originalProcedures.ContainsKey(window))
            {
                return;
            }
            if (menuProcedure == null)
            {
                menuProcedure = MenuWindowProcedure;
            }
            IntPtr original = SetWindowLongPtr(window, GWLP_WNDPROC, Marshal.GetFunctionPointerForDelegate(menuProcedure));
            if (original != IntPtr.Zero)
            {
                originalProcedures[window] = original;
            }
        }

        private IntPtr MenuWindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
        {
            IntPtr original;
            if (!originalProcedures.TryGetValue(window, out original))
            {
                return DefWindowProc(window, message, wParam, lParam);
            }
            if (message == WM_ERASEBKGND && wParam != IntPtr.Zero)
            {
                // The ground of the menu, and the border of it, are black, which is what the backdrop shows through (the system fills them with
                // the colour of menus, and at times after the window is on the backdrop: the patches at the edges, the corners and the
                // spaces between the items)
                RECT client;
                GetClientRect(window, out client);
                FillRect(wParam, ref client, GetStockObject(BLACK_BRUSH));
                return (IntPtr)1;
            }
            if (message == WM_NCPAINT)
            {
                IntPtr dc = GetWindowDC(window);
                if (dc != IntPtr.Zero)
                {
                    RECT outer;
                    RECT inner;
                    GetWindowRect(window, out outer);
                    GetClientRect(window, out inner);
                    POINT origin = new POINT();
                    ClientToScreen(window, ref origin);
                    int left = origin.x - outer.left;
                    int top = origin.y - outer.top;
                    ExcludeClipRect(dc, left, top, left + inner.right, top + inner.bottom);
                    RECT all = new RECT();
                    all.right = outer.right - outer.left;
                    all.bottom = outer.bottom - outer.top;
                    FillRect(dc, ref all, GetStockObject(BLACK_BRUSH));
                    ReleaseDC(window, dc);
                }
                return IntPtr.Zero;
            }
            if (message == MN_BUTTONUP && hotCommand != 0 && owner != IntPtr.Zero)
            {
                int command = hotCommand;
                hotCommand = 0;
                EndMenu();
                PostMessage(owner, WM_SYSCOMMAND_MESSAGE, (IntPtr)command, IntPtr.Zero);
                return IntPtr.Zero;
            }
            if (message == WM_NCDESTROY)
            {
                originalProcedures.Remove(window);
                glassWindows.Remove(window);
                glassReady.Remove(window);
                refreshWindows.Remove(window);
                pendingWindows.Remove(window);
            }
            return CallWindowProc(original, window, message, wParam, lParam);
        }

        // A submenu opens with the animation of menus: the system draws the window from a picture of it that has no alpha, and what is
        // left on the screen as the animation ends is that picture, opaque, until the parts of it are drawn again (as the mouse moves over
        // them). The animation is off while a menu is open; the setting is the user's, and is given back as the loop of the menu ends (it is
        // not written to the settings of the user, so it is not kept if the program is ended in the middle of it)
        private void SuspendMenuAnimation()
        {
            if (menuAnimationSuspended)
            {
                return;
            }
            int enabled = 0;
            if (SystemParametersInfo(SPI_GETMENUANIMATION, 0, ref enabled, 0) && enabled != 0 && SystemParametersInfo(SPI_SETMENUANIMATION, 0, IntPtr.Zero, 0))
            {
                menuAnimationSuspended = true;
            }
        }

        private void ResumeMenuAnimation()
        {
            if (menuAnimationSuspended)
            {
                SystemParametersInfo(SPI_SETMENUANIMATION, 0, new IntPtr(1), 0);
                menuAnimationSuspended = false;
            }
        }

        // Enter and Space on an item are taken as the click is: the menu is ended, and the command posted, with no fade of the system
        private IntPtr OnMenuKey(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code == MSGF_MENU && hotCommand != 0 && owner != IntPtr.Zero)
            {
                MSG message = (MSG)Marshal.PtrToStructure(lParam, typeof(MSG));
                if (message.message == WM_KEYDOWN && (message.wParam == (IntPtr)VK_RETURN || message.wParam == (IntPtr)VK_SPACE))
                {
                    int command = hotCommand;
                    hotCommand = 0;
                    EndMenu();
                    PostMessage(owner, WM_SYSCOMMAND_MESSAGE, (IntPtr)command, IntPtr.Zero);
                    return (IntPtr)1;
                }
            }
            return CallNextHookEx(keyHook, code, wParam, lParam);
        }

        private IntPtr OnThreadMessage(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && inMenuLoop)
            {
                CWPSTRUCT message = (CWPSTRUCT)Marshal.PtrToStructure(lParam, typeof(CWPSTRUCT));
                bool showing = message.message == WM_SHOWWINDOW ? message.wParam != IntPtr.Zero : IsWindowVisible(message.hwnd);
                if (showing && (message.message == WM_SHOWWINDOW || message.message == WM_WINDOWPOSCHANGED || message.message == WM_ERASEBKGND))
                {
                    StringBuilder name = new StringBuilder(16);
                    GetClassName(message.hwnd, name, name.Capacity);
                    if (name.ToString() == "#32768")
                    {
                        Subclass(message.hwnd);
                        RemoveShadow(message.hwnd);
                        bool known = glassWindows.Contains(message.hwnd);
                        if (known && message.message == WM_SHOWWINDOW)
                        {
                            // (a window that is shown has the theme given to it again: the number of a window that has been destroyed, as that of
                            // a submenu that is closed, is given to the next one that is made, which would be taken for one that has the theme)
                            glassWindows.Remove(message.hwnd);
                        }
                        MakeGlass(message.hwnd, true);
                        if (known && message.message == WM_SHOWWINDOW)
                        {
                            // (a window that the system shows again, as it does for a submenu that was left and is opened again, is drawn again on
                            // the backdrop: what it held may have been drawn when the backdrop was not there)
                            refreshWindows.Add(message.hwnd);
                            PostMessage(mainWindow, WM_REFRESHGLASS, IntPtr.Zero, IntPtr.Zero);
                        }
                        IntPtr handle = SendMessage(message.hwnd, MN_GETHMENU, IntPtr.Zero, IntPtr.Zero);
                        if (handle != IntPtr.Zero)
                        {
                            menuWindows[handle] = message.hwnd;
                        }
                    }
                }
            }
            return CallNextHookEx(messageHook, code, wParam, lParam);
        }

        // Shows the system menu with its top left corner at the point (in the pixels of the screen) and does what the item chosen from it
        // asks. The menu is shown without the animation of the system: the window of a menu that fades away as it closes is drawn into a
        // window of its own that has no backdrop and no corners, and is seen black
        public void Show(Window window, Point screenPoint)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            IntPtr menu = GetSystemMenu(hwnd, false);
            if (menu == IntPtr.Zero)
            {
                return;
            }
            SetForegroundWindow(hwnd);
            SuspendMenuAnimation();
            uint command = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_NOANIMATION, (int)Math.Round(screenPoint.X), (int)Math.Round(screenPoint.Y), hwnd, IntPtr.Zero);
            // (a message of no meaning, so that the thread leaves the loop of the menu as the system's own use of the menu does)
            PostMessage(hwnd, 0x0000, IntPtr.Zero, IntPtr.Zero);
            ResumeMenuAnimation();
            if (command != 0)
            {
                PostMessage(hwnd, WM_SYSCOMMAND_MESSAGE, (IntPtr)command, IntPtr.Zero);
            }
        }

        // SystemMenu Private Methods
        // An item, or a menu with its items, put in the menu at the position
        private void Insert(IntPtr menu, uint position, SystemMenuItem item)
        {
            if (item.IsSeparator)
            {
                InsertMenu(menu, position, MF_BYPOSITION | MF_SEPARATOR, UIntPtr.Zero, null);
                return;
            }
            if (item.Items.Count > 0)
            {
                IntPtr popup = CreatePopupMenu();
                item.Handle = popup;
                popups[popup] = item;
                uint at = 0;
                foreach (SystemMenuItem child in item.Items)
                {
                    Insert(popup, at, child);
                    ++at;
                }
                InsertMenu(menu, position, MF_BYPOSITION | MF_STRING | MF_POPUP, (UIntPtr)(long)popup.ToInt64(), Text(item.Header));
                return;
            }
            // (the low four bits of a command of the system menu are the system's own)
            item.Command = nextCommand;
            nextCommand += 0x10;
            commands[item.Command] = item;
            InsertMenu(menu, position, MF_BYPOSITION | MF_STRING | (item.IsChecked ? MF_CHECKED : 0) | (item.IsEnabled ? 0 : MF_GRAYED),
                       (UIntPtr)(uint)item.Command, Text(item.Header));
            owners[item] = menu;
        }

        private sealed class SystemItem
        {
            public uint Command;
            public string Text = "";
            public bool Separator;
            public bool Grayed;
            public bool Default;
        }

        private static void AddSpacers(IntPtr menu)
        {
            InsertMenu(menu, 0, MF_BYPOSITION | MF_SEPARATOR, UIntPtr.Zero, null);
            InsertMenu(menu, (uint)GetMenuItemCount(menu), MF_BYPOSITION | MF_SEPARATOR, UIntPtr.Zero, null);
        }

        // The items that the system has in its menu (the text with its key), taken out of it
        private static List<SystemItem> TakeSystemItems(IntPtr menu)
        {
            List<SystemItem> taken = new List<SystemItem>();
            int count = GetMenuItemCount(menu);
            for (uint at = 0; at < (uint)count; ++at)
            {
                MENUITEMINFO info = new MENUITEMINFO();
                info.cbSize = (uint)Marshal.SizeOf(typeof(MENUITEMINFO));
                info.fMask = MIIM_FTYPE | MIIM_ID | MIIM_STATE | MIIM_STRING;
                if (!GetMenuItemInfo(menu, at, true, ref info))
                {
                    continue;
                }
                SystemItem item = new SystemItem();
                item.Command = info.wID;
                item.Separator = (info.fType & MFT_SEPARATOR) != 0;
                item.Grayed = (info.fState & MFS_GRAYED) != 0;
                item.Default = (info.fState & MFS_DEFAULT) != 0;
                if (!item.Separator && info.cch > 0)
                {
                    uint length = info.cch + 1;
                    IntPtr buffer = Marshal.AllocHGlobal((int)length * 2);
                    info.cch = length;
                    info.dwTypeData = buffer;
                    if (GetMenuItemInfo(menu, at, true, ref info))
                    {
                        item.Text = Marshal.PtrToStringUni(buffer);
                    }
                    Marshal.FreeHGlobal(buffer);
                }
                taken.Add(item);
            }
            for (int at = count - 1; at >= 0; --at)
            {
                DeleteMenu(menu, (uint)at, MF_BYPOSITION);
            }
            return taken;
        }

        // Every item of the menu, and of the menus in it, is drawn by this: its text is kept, and the item is told to ask for its size
        // and its drawing
        private void MakeOwnerDrawn(IntPtr menu)
        {
            int count = GetMenuItemCount(menu);
            for (uint at = 0; at < (uint)count; ++at)
            {
                MENUITEMINFO info = new MENUITEMINFO();
                info.cbSize = (uint)Marshal.SizeOf(typeof(MENUITEMINFO));
                info.fMask = MIIM_FTYPE | MIIM_ID | MIIM_SUBMENU | MIIM_STRING | MIIM_STATE;
                if (!GetMenuItemInfo(menu, at, true, ref info))
                {
                    continue;
                }
                if ((info.fType & MFT_OWNERDRAW) != 0)
                {
                    // (made before)
                    if (info.hSubMenu != IntPtr.Zero)
                    {
                        MakeOwnerDrawn(info.hSubMenu);
                    }
                    continue;
                }
                Entry entry = new Entry();
                entry.Separator = (info.fType & MFT_SEPARATOR) != 0;
                entry.Submenu = info.hSubMenu != IntPtr.Zero;
                entry.Command = info.wID & 0xFFF0;
                // (the default item of the system menu is Close, which the system shows bold; it makes it the default only when the menu is
                // shown, so Close is taken as it)
                entry.Bold = (info.fState & MFS_DEFAULT) != 0 || (!entry.Separator && !entry.Submenu && entry.Command == 0xF060 && info.wID >= 0xF000);
                // (the first and the last item of a menu are the room that is left at its top and bottom)
                entry.Spacer = entry.Separator && (at == 0 || at == (uint)count - 1);
                if (!entry.Separator)
                {
                    string text = "";
                    if (info.cch > 0)
                    {
                        uint length = info.cch + 1;
                        IntPtr buffer = Marshal.AllocHGlobal((int)length * 2);
                        info.cch = length;
                        info.dwTypeData = buffer;
                        if (GetMenuItemInfo(menu, at, true, ref info))
                        {
                            text = Marshal.PtrToStringUni(buffer);
                        }
                        Marshal.FreeHGlobal(buffer);
                    }
                    int tab = text.IndexOf('\t');
                    entry.Gesture = tab >= 0 ? text.Substring(tab + 1) : "";
                    entry.Text = Plain(tab >= 0 ? text.Substring(0, tab) : text);
                }
                SystemMenuItem source;
                if (entry.Submenu)
                {
                    popups.TryGetValue(info.hSubMenu, out source);
                }
                else
                {
                    commands.TryGetValue((int)info.wID, out source);
                }
                entry.Source = source;
                entries.Add(entry);
                MENUITEMINFO change = new MENUITEMINFO();
                change.cbSize = (uint)Marshal.SizeOf(typeof(MENUITEMINFO));
                change.fMask = MIIM_FTYPE | MIIM_DATA | MIIM_STATE;
                // (a separator is made an item that is drawn here and cannot be chosen: the system draws a separator itself, and not on
                // the backdrop)
                change.fType = entry.Separator ? MFT_OWNERDRAW : info.fType | MFT_OWNERDRAW;
                change.fState = entry.Separator ? MFS_GRAYED : info.fState;
                change.dwItemData = (UIntPtr)(uint)entries.Count;
                SetMenuItemInfo(menu, at, true, ref change);
                if (entry.Submenu)
                {
                    MakeOwnerDrawn(info.hSubMenu);
                }
            }
        }

        // The state of the items of a menu, as the items have it now
        private void Refresh(SystemMenuItem menu)
        {
            foreach (SystemMenuItem child in menu.Items)
            {
                if (child.IsSeparator || child.Items.Count > 0)
                {
                    continue;
                }
                IntPtr owner;
                if (owners.TryGetValue(child, out owner))
                {
                    CheckMenuItem(owner, (uint)child.Command, MF_BYCOMMAND | (child.IsChecked ? MF_CHECKED : MF_UNCHECKED));
                    EnableMenuItem(owner, (uint)child.Command, MF_BYCOMMAND | (child.IsEnabled && child.IsVisible ? MF_ENABLED : MF_GRAYED));
                }
            }
        }

        // The window procedure: the commands of the items, a menu that is about to be shown, and the size and the drawing of the items
        private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_SYSCOMMAND = 0x0112;
            const int WM_COMMAND = 0x0111;
            const int WM_INITMENUPOPUP = 0x0117;
            const int WM_MEASUREITEM = 0x002C;
            const int WM_DRAWITEM = 0x002B;
            const int WM_EXITMENULOOP = 0x0212;
            const int WM_ENTERMENULOOP = 0x0211;
            const int WM_MENUSELECT = 0x011F;
            if (message == WM_SYSCOMMAND || message == WM_COMMAND)
            {
                int command = message == WM_SYSCOMMAND ? (int)(wParam.ToInt64() & 0xFFF0) : (int)(wParam.ToInt64() & 0xFFFF);
                SystemMenuItem item;
                if (commands.TryGetValue(command, out item))
                {
                    handled = true;
                    if (item.IsCheckable)
                    {
                        item.IsChecked = !item.IsChecked;
                    }
                    item.RaiseClick();
                }
            }
            else if (message == WM_MENUSELECT)
            {
                // (what is under the mouse in the menu, for the click: see MenuWindowProcedure)
                uint flags = (uint)((wParam.ToInt64() >> 16) & 0xFFFF);
                bool closed = flags == 0xFFFF && lParam == IntPtr.Zero;
                bool usable = !closed && (flags & (MF_GRAYED | MF_DISABLED | MF_POPUP | MF_SEPARATOR)) == 0 && lParam != IntPtr.Zero;
                hotCommand = usable ? (int)(wParam.ToInt64() & 0xFFFF) : 0;
                owner = hwnd;
            }
            else if (message == WM_INITMENUPOPUP)
            {
                SystemMenuItem menu;
                if (popups.TryGetValue(wParam, out menu))
                {
                    menu.RaiseOpening();
                    Refresh(menu);
                }
                // (any item that the system has made or changed since is drawn by this too, so that all the items have the one size)
                MakeOwnerDrawn(wParam);
            }
            else if (message == WM_REFRESHGLASS)
            {
                foreach (IntPtr refresh in refreshWindows)
                {
                    if (glassWindows.Contains(refresh))
                    {
                        RefreshGlass(refresh);
                    }
                }
                refreshWindows.Clear();
                handled = true;
            }
            else if (message == WM_ARROWS)
            {
                // (posted by the drawing of a highlighted item, and taken as soon as the system has drawn its own arrow over it)
                DrawPendingArrows();
                handled = true;
            }
            else if (message == WM_ENTERMENULOOP)
            {
                inMenuLoop = true;
                SuspendMenuAnimation();
            }
            else if (message == WM_EXITMENULOOP)
            {
                inMenuLoop = false;
                ResumeMenuAnimation();
                // (the windows of the menus are made again the next time)
                glassWindows.Clear();
                glassReady.Clear();
                pendingWindows.Clear();
                refreshWindows.Clear();
                menuWindows.Clear();
            }
            else if (message == WM_MEASUREITEM)
            {
                MEASUREITEMSTRUCT measure = (MEASUREITEMSTRUCT)Marshal.PtrToStructure(lParam, typeof(MEASUREITEMSTRUCT));
                if (measure.CtlType == ODT_MENU && measure.itemData != UIntPtr.Zero && (int)(uint)measure.itemData <= entries.Count)
                {
                    Entry entry = entries[(int)(uint)measure.itemData - 1];
                    Size size = Measure(entry);
                    measure.itemWidth = (uint)Math.Round(size.Width * scale);
                    measure.itemHeight = (uint)Math.Round(size.Height * scale);
                    Marshal.StructureToPtr(measure, lParam, false);
                    handled = true;
                    return new IntPtr(1);
                }
            }
            else if (message == WM_DRAWITEM)
            {
                DRAWITEMSTRUCT draw = (DRAWITEMSTRUCT)Marshal.PtrToStructure(lParam, typeof(DRAWITEMSTRUCT));
                if (draw.CtlType == ODT_MENU && draw.itemData != UIntPtr.Zero && (int)(uint)draw.itemData <= entries.Count)
                {
                    Draw(entries[(int)(uint)draw.itemData - 1], draw);
                    handled = true;
                    return new IntPtr(1);
                }
            }
            return IntPtr.Zero;
        }

        // The size of an item in the units of WPF: as wide as its text, its key and its icon need, and 32 high (a separator is 9)
        private Size Measure(Entry entry)
        {
            if (entry.Source != null && !entry.Source.IsVisible)
            {
                return new Size(1, 0);
            }
            if (entry.Spacer)
            {
                return new Size(120, SpacerHeight);
            }
            if (entry.Separator)
            {
                return new Size(120, SeparatorHeight);
            }
            double width = TextGutter + Format(entry.Text, Brushes.Black, entry.Bold).WidthIncludingTrailingWhitespace;
            if (entry.Gesture.Length > 0)
            {
                width += 24 + 10 + new FormattedText(entry.Gesture, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 11, Brushes.Black, pixelsPerDip).WidthIncludingTrailingWhitespace;
            }
            width += entry.Submenu ? 36 : 16;
            return new Size(Math.Max(width, 190), ItemHeight);
        }

        // An item drawn by WPF into a bitmap that has alpha, and blended onto the menu
        private void Draw(Entry entry, DRAWITEMSTRUCT draw)
        {
            int width = draw.rcItem.right - draw.rcItem.left;
            int height = draw.rcItem.bottom - draw.rcItem.top;
            if (width <= 0 || height <= 0)
            {
                return;
            }
            // (the first drawing of the window of a menu is on an opaque ground, and the backdrop is started: a moment later the window
            // is drawn again over the backdrop, which is not black as it would have been in between)
            IntPtr menuWindow = IntPtr.Zero;
            bool onGlass = false;
            if (glass)
            {
                // (the first drawing of a menu is into a bitmap of the system's, which is of no window: the window is the one that the
                // hook has seen for the menu that the item is of)
                if (draw.hwndItem == IntPtr.Zero || !menuWindows.TryGetValue(draw.hwndItem, out menuWindow))
                {
                    menuWindow = WindowFromDC(draw.hDC);
                }
                MakeGlass(menuWindow, false);
                onGlass = glassReady.Contains(menuWindow);
            }
            // The system draws the arrow of an item that has a menu after it has been drawn here and before the next item is asked for: the
            // arrows of the items before this one are drawn over on this device now, as it is the one of the first drawing of a menu (a
            // bitmap of the system's, not of the window)
            for (int at = pendingArrows.Count - 1; at >= 0; --at)
            {
                PendingArrow earlier = pendingArrows[at];
                if (earlier.Menu == draw.hwndItem && earlier.Item.top < draw.rcItem.top)
                {
                    DrawArrow(draw.hDC, earlier.Item, earlier.Highlighted, earlier.OnGlass);
                    pendingArrows.RemoveAt(at);
                }
            }
            // (the system leaves out of the clip the place where it draws the arrow of a menu itself, after this: the whole of the item is
            // drawn here, and the arrow is left to the system)
            SelectClipRgn(draw.hDC, IntPtr.Zero);
            IntersectClipRect(draw.hDC, draw.rcItem.left, draw.rcItem.top, draw.rcItem.right, draw.rcItem.bottom);
            double w = width / scale;
            double h = height / scale;
            bool selected = (draw.itemState & ODS_SELECTED) != 0;
            bool grayed = (draw.itemState & (ODS_GRAYED | ODS_DISABLED)) != 0;
            bool isChecked = (draw.itemState & ODS_CHECKED) != 0;
            bool bold = entry.Bold || (draw.itemState & ODS_DEFAULT) != 0;
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext context = visual.RenderOpen())
            {
                context.PushTransform(new ScaleTransform(scale, scale));
                if (!onGlass)
                {
                    context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xf5, 0xf5, 0xf8)), null, new Rect(0, 0, w, h));
                }
                if (entry.Spacer)
                {
                }
                else if (entry.Separator)
                {
                    context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xd0, 0xd0, 0xd7)), null, new Rect(12, Math.Floor(h / 2), w - 24, 1));
                }
                else
                {
                    if (selected && !grayed)
                    {
                        context.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xc9, 0xde, 0xf5)), null, new Rect(4, 1, w - 8, h - 2), 4, 4);
                    }
                    Brush ink = grayed ? new SolidColorBrush(Color.FromRgb(0x8c, 0x8c, 0x94)) : new SolidColorBrush(Color.FromRgb(0x1e, 0x1e, 0x1e));
                    Brush iconInk = ink;
                    if (!grayed && entry.Source != null && !string.IsNullOrEmpty(entry.Source.IconColor))
                    {
                        iconInk = new SolidColorBrush((Color)ColorConverter.ConvertFromString(entry.Source.IconColor));
                    }
                    Pen pen = new Pen(iconInk, 1.6);
                    pen.LineJoin = PenLineJoin.Round;
                    pen.StartLineCap = PenLineCap.Round;
                    pen.EndLineCap = PenLineCap.Round;
                    string iconData = entry.Source != null ? entry.Source.IconData : SystemIcon(entry.Command);
                    bool hasIcon = iconData != null;
                    if (isChecked && hasIcon)
                    {
                        context.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xc9, 0xe0, 0xf5)), null, new Rect(10, (h - 24) / 2, 24, 24), 3, 3);
                    }
                    if (hasIcon || isChecked)
                    {
                        // (a 24 by 24 drawing, shown 16 by 16 in the gutter)
                        context.PushTransform(new TranslateTransform(14, (h - 16) / 2));
                        context.PushTransform(new ScaleTransform(16.0 / 24.0, 16.0 / 24.0));
                        if (hasIcon && iconData.IndexOf('#') >= 0)
                        {
                            Icons.DrawParts(context, iconData, iconInk, 1.6);
                        }
                        else
                        {
                            context.DrawGeometry(null, pen, Geometry.Parse(hasIcon ? iconData.Replace('|', ' ') : "M4,12.5 L9.5,18 L20,6.5"));
                        }
                        context.Pop();
                        context.Pop();
                    }
                    if (entry.Submenu)
                    {
                        Pen arrow = new Pen(new SolidColorBrush(Color.FromRgb(0x1e, 0x1e, 0x1e)), 1.4);
                        context.PushTransform(new TranslateTransform(w - ArrowFromRight, h / 2 - 4));
                        context.DrawGeometry(null, arrow, Geometry.Parse("M0,0 L4,4 L0,8"));
                        context.Pop();
                    }
                    FormattedText text = Format(entry.Text, ink, bold);
                    context.DrawText(text, new Point(TextGutter, (h - text.Height) / 2));
                    if (entry.Gesture.Length > 0)
                    {
                        // (the keys on a keycap, as in the tooltips and the other menus: a frame of a hair with round corners, the text at 11)
                        FormattedText gesture = new FormattedText(entry.Gesture, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 11,
                            new SolidColorBrush(Color.FromRgb(0x5a, 0x5a, 0x5a)), pixelsPerDip);
                        double capWidth = gesture.WidthIncludingTrailingWhitespace + 10;
                        Rect cap = new Rect(w - 16 - capWidth, (h - 18) / 2, capWidth, 18);
                        context.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xfa, 0xfa, 0xfa)), new Pen(new SolidColorBrush(Color.FromRgb(0xd0, 0xd0, 0xd7)), 1), cap, 3, 3);
                        context.DrawText(gesture, new Point(cap.X + 5, cap.Y + (18 - gesture.Height) / 2));
                    }
                }
                context.Pop();
            }
            if (entry.Submenu && menuWindow != IntPtr.Zero)
            {
                // (the system draws the arrow of a menu after this, in the colour of the text of a highlighted item, which is not seen on
                // this highlight, and with a ground that cuts into the arrow drawn here: it is drawn over once the system has done)
                pendingArrows.Add(new PendingArrow(menuWindow, draw.hwndItem, draw.rcItem, selected && !grayed, onGlass));
                PostMessage(mainWindow, WM_ARROWS, IntPtr.Zero, IntPtr.Zero);
            }
            BlitVisual(draw.hDC, draw.rcItem.left, draw.rcItem.top, width, height, visual, onGlass);
        }

        // A drawing of WPF, put onto a device with its alpha; the place it is put on is made clear first where the window is glass
        private void BlitVisual(IntPtr dc, int x, int y, int width, int height, DrawingVisual visual, bool clear)
        {
            RenderTargetBitmap picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            picture.Render(visual);
            byte[] pixels = new byte[width * height * 4];
            picture.CopyPixels(pixels, width * 4, 0);
            BITMAPINFOHEADER header = new BITMAPINFOHEADER();
            header.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            header.biWidth = width;
            header.biHeight = -height;
            header.biPlanes = 1;
            header.biBitCount = 32;
            IntPtr bits;
            IntPtr bitmap = CreateDIBSection(IntPtr.Zero, ref header, 0, out bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero)
            {
                return;
            }
            Marshal.Copy(pixels, 0, bits, pixels.Length);
            IntPtr memory = CreateCompatibleDC(dc);
            IntPtr previous = SelectObject(memory, bitmap);
            if (clear)
            {
                // (black has no alpha on the glass: the backdrop shows where nothing is drawn)
                RECT area = new RECT();
                area.left = x;
                area.top = y;
                area.right = x + width;
                area.bottom = y + height;
                FillRect(dc, ref area, GetStockObject(BLACK_BRUSH));
            }
            BLENDFUNCTION blend = new BLENDFUNCTION();
            blend.BlendOp = 0;
            blend.BlendFlags = 0;
            blend.SourceConstantAlpha = 255;
            blend.AlphaFormat = AC_SRC_ALPHA;
            AlphaBlend(dc, x, y, width, height, memory, 0, 0, width, height, blend);
            SelectObject(memory, previous);
            DeleteDC(memory);
            DeleteObject(bitmap);
        }

        // The arrows that are waiting are drawn on the device of their window (used when the system has drawn its own after the last item)
        private void DrawPendingArrows()
        {
            foreach (PendingArrow arrow in pendingArrows)
            {
                IntPtr dc = GetDC(arrow.Window);
                if (dc != IntPtr.Zero)
                {
                    DrawArrow(dc, arrow.Item, arrow.Highlighted, arrow.OnGlass);
                    ReleaseDC(arrow.Window, dc);
                }
            }
            pendingArrows.Clear();
        }

        // The arrow of an item, over the one that the system has drawn
        private void DrawArrow(IntPtr dc, RECT item, bool highlighted, bool onGlass)
        {
            int width = item.right - item.left;
            int height = item.bottom - item.top;
            int strip = (int)Math.Round(StripWidth * scale);
            if (width <= strip || height <= 0)
            {
                return;
            }
            double w = width / scale;
            double h = height / scale;
            DrawingVisual visual = new DrawingVisual();
            using (DrawingContext context = visual.RenderOpen())
            {
                context.PushTransform(new ScaleTransform(scale, scale));
                // (the strip at the right of the item, cut to the highlight)
                if (highlighted)
                {
                    context.PushTransform(new TranslateTransform(-(w - strip / scale), 0));
                    context.PushClip(new RectangleGeometry(new Rect(4, 1, w - 8, h - 2), 4, 4));
                    context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xc9, 0xde, 0xf5)), null, new Rect(0, 0, w, h));
                    context.Pop();
                    context.Pop();
                }
                else if (!onGlass)
                {
                    context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xf5, 0xf5, 0xf8)), null, new Rect(0, 0, strip / scale, h));
                }
                Pen arrow = new Pen(new SolidColorBrush(Color.FromRgb(0x1e, 0x1e, 0x1e)), 1.4);
                context.PushTransform(new TranslateTransform(StripWidth - ArrowFromRight, h / 2 - 4));
                context.DrawGeometry(null, arrow, Geometry.Parse("M0,0 L4,4 L0,8"));
                context.Pop();
                context.Pop();
            }
            BlitVisual(dc, item.right - strip, item.top, strip, height, visual, onGlass && !highlighted);
        }

        // The drawings of the commands of the system (a box of 24 by 24, as the others)
        private static string SystemIcon(uint command)
        {
            if (command == 0xF020)
            {
                return "M5,18 H19";
            }
            if (command == 0xF030)
            {
                return "M5.5,5.5 H18.5 V18.5 H5.5 Z";
            }
            if (command == 0xF120)
            {
                return "M8,8 V5.5 H18.5 V16 H16 M5.5,8 H16 V18.5 H5.5 Z";
            }
            if (command == 0xF060)
            {
                return "M5.5,5.5 L18.5,18.5 M18.5,5.5 L5.5,18.5";
            }
            return null;
        }

        // The window of a menu is given the acrylic backdrop and rounded corners, once
        private void MakeGlass(IntPtr window, bool immediate)
        {
            if (window == IntPtr.Zero || !glassWindows.Add(window))
            {
                return;
            }
            ACCENT_POLICY accent = new ACCENT_POLICY();
            accent.AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND;
            accent.AccentFlags = 0;
            // (the colour of the tint, as a number that has alpha, blue, green and red: the light grey of the panels)
            accent.GradientColor = 0xB0F3F3F3u;
            IntPtr data = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(ACCENT_POLICY)));
            Marshal.StructureToPtr(accent, data, false);
            WINDOWCOMPOSITIONATTRIBDATA attribute = new WINDOWCOMPOSITIONATTRIBDATA();
            attribute.Attribute = WCA_ACCENT_POLICY;
            attribute.Data = data;
            attribute.SizeOfData = Marshal.SizeOf(typeof(ACCENT_POLICY));
            SetWindowCompositionAttribute(window, ref attribute);
            Marshal.FreeHGlobal(data);
            int round = 2;
            DwmSetWindowAttribute(window, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            // (the window manager fades a window out when it goes, from what it has of it with no backdrop: a black box with square corners)
            int disabled = 1;
            DwmSetWindowAttribute(window, DWMWA_TRANSITIONS_FORCEDISABLED, ref disabled, sizeof(int));
            // (a moment later the window is drawn again, on the backdrop; the timer is the system's, as the loop of a menu does not run the
            // timers of WPF)
            if (immediate)
            {
                // (the window is not drawn yet: the first drawing of it is on the backdrop)
                glassReady.Add(window);
                refreshWindows.Add(window);
                PostMessage(mainWindow, WM_REFRESHGLASS, IntPtr.Zero, IntPtr.Zero);
            }
            // (and once more a moment later, for what the first did not reach)
            pendingWindows.Add(window);
            StartTimer();
        }

        // The frame of the window of a menu is made again (the corners) and the whole of it is drawn again (the backdrop)
        private static void RefreshGlass(IntPtr window)
        {
            if (!IsWindowVisible(window))
            {
                return;
            }
            SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            RedrawWindow(window, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ALLCHILDREN | RDW_ERASE | RDW_FRAME | RDW_UPDATENOW);
        }

        private void StartTimer()
        {
            if (timer == UIntPtr.Zero)
            {
                timerProcedure = OnTimer;
                timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, 30, timerProcedure);
            }
        }

        private void OnTimer(IntPtr window, uint message, UIntPtr id, uint time)
        {
            KillTimer(IntPtr.Zero, timer);
            timer = UIntPtr.Zero;
            foreach (IntPtr pending in pendingWindows)
            {
                if (glassWindows.Contains(pending))
                {
                    glassReady.Add(pending);
                    RefreshGlass(pending);
                }
            }
            pendingWindows.Clear();
            DrawPendingArrows();
        }

        // The text of an item in the font of the window, 13 units high
        private FormattedText Format(string text, Brush brush, bool bold)
        {
            return new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? boldTypeface : typeface, 13, brush, pixelsPerDip);
        }

        // The text of the system, where the character of the key is marked with an ampersand
        private static string Text(string header)
        {
            if (header == null)
            {
                return "";
            }
            return header.Replace("&", "&&").Replace("_", "&");
        }

        // The text without the ampersands that mark the keys
        private static string Plain(string text)
        {
            System.Text.StringBuilder plain = new System.Text.StringBuilder();
            for (int at = 0; at < text.Length; ++at)
            {
                if (text[at] == '&')
                {
                    if (at + 1 < text.Length && text[at + 1] == '&')
                    {
                        plain.Append('&');
                        ++at;
                    }
                    continue;
                }
                plain.Append(text[at]);
            }
            return plain.ToString();
        }

        private struct PendingArrow
        {
            public PendingArrow(IntPtr window, IntPtr menu, RECT item, bool highlighted, bool onGlass)
            {
                Window = window;
                Menu = menu;
                Item = item;
                Highlighted = highlighted;
                OnGlass = onGlass;
            }

            public IntPtr Window;
            public IntPtr Menu;
            public RECT Item;
            public bool Highlighted;
            public bool OnGlass;
        }

        private sealed class Entry
        {
            public string Text = "";
            public string Gesture = "";
            public bool Separator;
            public bool Submenu;
            public bool Bold;
            public bool Spacer;
            public uint Command;
            public SystemMenuItem Source;
        }

        private readonly Dictionary<int, SystemMenuItem> commands = new Dictionary<int, SystemMenuItem>();
        private readonly Dictionary<IntPtr, SystemMenuItem> popups = new Dictionary<IntPtr, SystemMenuItem>();
        private readonly Dictionary<SystemMenuItem, IntPtr> owners = new Dictionary<SystemMenuItem, IntPtr>();
        private readonly List<Entry> entries = new List<Entry>();
        private readonly HashSet<IntPtr> glassWindows = new HashSet<IntPtr>();
        private readonly HashSet<IntPtr> glassReady = new HashSet<IntPtr>();
        private readonly List<IntPtr> pendingWindows = new List<IntPtr>();
        private readonly Dictionary<IntPtr, IntPtr> originalProcedures = new Dictionary<IntPtr, IntPtr>();
        private WindowProcedure menuProcedure;
        private delegate IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        private bool menuAnimationSuspended;
        private int hotCommand;
        private IntPtr owner;
        private readonly Dictionary<IntPtr, IntPtr> menuWindows = new Dictionary<IntPtr, IntPtr>();
        private readonly List<IntPtr> refreshWindows = new List<IntPtr>();
        private readonly List<PendingArrow> pendingArrows = new List<PendingArrow>();
        private IntPtr mainWindow = IntPtr.Zero;
        private bool inMenuLoop;
        private IntPtr messageHook = IntPtr.Zero;
        private IntPtr keyHook = IntPtr.Zero;
        private HookProcedure keyHookProcedure;
        private HookProcedure messageHookProcedure;
        private delegate IntPtr HookProcedure(int code, IntPtr wParam, IntPtr lParam);
        private UIntPtr timer = UIntPtr.Zero;
        private TimerProcedure timerProcedure;
        private delegate void TimerProcedure(IntPtr window, uint message, UIntPtr id, uint time);
        private readonly Typeface typeface = new Typeface("Segoe UI");
        private readonly Typeface boldTypeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        private int nextCommand = 0x0100;
        private double scale = 1.0;
        private double pixelsPerDip = 1.0;
        private bool glass;

        // The height of an item and of a separator, and where the text of an item starts (the icons and checks are before it)
        private const double ItemHeight = 32;
        private const double SeparatorHeight = 9;
        private const double SpacerHeight = 5;
        // The arrow of a menu is this far from the right edge of its item, and the strip at the right that is drawn over the system's arrow
        private const double ArrowFromRight = 20;
        private const double StripWidth = 40;
        private const double TextGutter = 44;

        private const uint MF_BYCOMMAND = 0x0000;
        private const uint MF_BYPOSITION = 0x0400;
        private const uint MF_STRING = 0x0000;
        private const uint MF_SEPARATOR = 0x0800;
        private const uint MF_POPUP = 0x0010;
        private const uint MF_CHECKED = 0x0008;
        private const uint MF_UNCHECKED = 0x0000;
        private const uint MF_GRAYED = 0x0001;
        private const uint MF_ENABLED = 0x0000;
        private const uint MFT_SEPARATOR = 0x0800;
        private const uint MFT_OWNERDRAW = 0x0100;
        private const uint MIIM_FTYPE = 0x0100;
        private const uint MIIM_ID = 0x0002;
        private const uint MIIM_STATE = 0x0001;
        private const uint MFS_GRAYED = 0x0003;
        private const uint MFS_DEFAULT = 0x1000;
        private const int WH_CALLWNDPROC = 4;
        private const int WH_MSGFILTER = -1;
        private const int MSGF_MENU = 2;
        private const uint WM_KEYDOWN = 0x0100;
        private const int VK_RETURN = 0x0D;
        private const int VK_SPACE = 0x20;
        private const uint WM_SHOWWINDOW = 0x0018;
        private const uint WM_WINDOWPOSCHANGED = 0x0047;
        private const uint WM_WINDOWPOSCHANGING = 0x0046;
        private const uint WM_DESTROY = 0x0002;
        private const int SWP_HIDEWINDOW = 0x0080;
        private const uint MN_BUTTONUP = 0x01EF;
        private const uint WM_NCDESTROY = 0x0082;
        private const int GWLP_WNDPROC = -4;
        private const uint MF_DISABLED = 0x0002;
        private const uint WM_ERASEBKGND = 0x0014;
        private const uint WM_NCPAINT = 0x0085;
        private const uint SPI_GETMENUANIMATION = 0x1002;
        private const uint SPI_SETMENUANIMATION = 0x1003;
        private const int MN_GETHMENU = 0x01E1;
        private const uint TPM_RETURNCMD = 0x0100;
        private const uint TPM_NOANIMATION = 0x4000;
        private const int WM_SYSCOMMAND_MESSAGE = 0x0112;
        private const int WM_ARROWS = 0x8000 + 0x4D;
        private const int WM_REFRESHGLASS = 0x8000 + 0x4E;
        private const uint RDW_FRAME = 0x0400;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;
        private const uint MIIM_SUBMENU = 0x0004;
        private const uint MIIM_DATA = 0x0020;
        private const uint MIIM_STRING = 0x0040;
        private const uint ODT_MENU = 1;
        private const uint ODS_SELECTED = 0x0001;
        private const uint ODS_GRAYED = 0x0002;
        private const uint ODS_DISABLED = 0x0004;
        private const uint ODS_CHECKED = 0x0008;
        private const uint ODS_DEFAULT = 0x0020;
        private const int BLACK_BRUSH = 4;
        private const uint RDW_INVALIDATE = 0x0001;
        private const uint RDW_ERASE = 0x0004;
        private const uint RDW_ALLCHILDREN = 0x0080;
        private const uint RDW_UPDATENOW = 0x0100;
        private const byte AC_SRC_ALPHA = 1;
        private const int WCA_ACCENT_POLICY = 19;
        private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;
        private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MENUITEMINFO
        {
            public uint cbSize;
            public uint fMask;
            public uint fType;
            public uint fState;
            public uint wID;
            public IntPtr hSubMenu;
            public IntPtr hbmpChecked;
            public IntPtr hbmpUnchecked;
            public UIntPtr dwItemData;
            public IntPtr dwTypeData;
            public uint cch;
            public IntPtr hbmpItem;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MEASUREITEMSTRUCT
        {
            public uint CtlType;
            public uint CtlID;
            public uint itemID;
            public uint itemWidth;
            public uint itemHeight;
            public UIntPtr itemData;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DRAWITEMSTRUCT
        {
            public uint CtlType;
            public uint CtlID;
            public uint itemID;
            public uint itemAction;
            public uint itemState;
            public IntPtr hwndItem;
            public IntPtr hDC;
            public RECT rcItem;
            public UIntPtr itemData;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CWPSTRUCT
        {
            public IntPtr lParam;
            public IntPtr wParam;
            public uint message;
            public IntPtr hwnd;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ACCENT_POLICY
        {
            public int AccentState;
            public int AccentFlags;
            public uint GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWCOMPOSITIONATTRIBDATA
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetSystemMenu(IntPtr window, bool revert);

        [DllImport("user32.dll")]
        private static extern IntPtr CreatePopupMenu();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool InsertMenu(IntPtr menu, uint position, uint flags, UIntPtr id, string text);

        [DllImport("user32.dll")]
        private static extern uint CheckMenuItem(IntPtr menu, uint id, uint flags);

        [DllImport("user32.dll")]
        private static extern bool EnableMenuItem(IntPtr menu, uint id, uint flags);

        [DllImport("user32.dll")]
        private static extern bool DeleteMenu(IntPtr menu, uint position, uint flags);

        [DllImport("user32.dll")]
        private static extern int GetMenuItemCount(IntPtr menu);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetMenuItemInfo(IntPtr menu, uint item, bool byPosition, ref MENUITEMINFO info);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetMenuItemInfo(IntPtr menu, uint item, bool byPosition, ref MENUITEMINFO info);

        [DllImport("user32.dll")]
        private static extern UIntPtr SetTimer(IntPtr window, UIntPtr id, uint elapse, TimerProcedure procedure);

        [DllImport("user32.dll")]
        private static extern bool KillTimer(IntPtr window, UIntPtr id);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int hook, HookProcedure procedure, IntPtr module, uint thread);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int count);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr window);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr window, IntPtr dc);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
        private static extern IntPtr GetClassLongPtr64(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")]
        private static extern IntPtr SetClassLongPtr64(IntPtr window, int index, IntPtr value);

        [DllImport("user32.dll", EntryPoint = "GetClassLongW")]
        private static extern uint GetClassLong32(IntPtr window, int index);

        [DllImport("user32.dll", EntryPoint = "SetClassLongW")]
        private static extern uint SetClassLong32(IntPtr window, int index, uint value);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

        [DllImport("user32.dll")]
        private static extern IntPtr CallWindowProc(IntPtr procedure, IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowDC(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out RECT area);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr window, out RECT area);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr window, ref POINT point);

        [DllImport("gdi32.dll")]
        private static extern int ExcludeClipRect(IntPtr dc, int left, int top, int right, int bottom);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint parameter, ref int value, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint parameter, IntPtr value, uint flags);

        [DllImport("user32.dll")]
        private static extern bool EndMenu();

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr parameters);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        private static extern bool SetMenuDefaultItem(IntPtr menu, uint item, uint byPosition);

        [DllImport("gdi32.dll")]
        private static extern int SelectClipRgn(IntPtr dc, IntPtr region);

        [DllImport("gdi32.dll")]
        private static extern int IntersectClipRect(IntPtr dc, int left, int top, int right, int bottom);

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr window, IntPtr area, IntPtr region, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromDC(IntPtr dc);

        [DllImport("user32.dll")]
        private static extern int FillRect(IntPtr dc, ref RECT area, IntPtr brush);

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr window, ref WINDOWCOMPOSITIONATTRIBDATA data);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr dc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr item);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr GetStockObject(int item);

        [DllImport("msimg32.dll")]
        private static extern bool AlphaBlend(IntPtr destination, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY,
                                              int sourceWidth, int sourceHeight, BLENDFUNCTION blend);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }
}
