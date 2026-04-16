#nullable disable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using CefSharp;
using CefSharp.Wpf;
using CefSharp.Handler;

namespace BrowserApp
{
    public class BrowserTab : INotifyPropertyChanged
    {
        private string _title;
        public string Title { get { return _title; } set { _title = value; OnPropertyChanged("Title"); } }
        private string _faviconUrl;
        public string FaviconUrl { get { return _faviconUrl; } set { _faviconUrl = value; OnPropertyChanged("FaviconUrl"); } }
        public ChromiumWebBrowser Browser { get; set; }
        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
    }

    public class TabFolder : INotifyPropertyChanged
    {
        private string _folderName;
        public string FolderName { get { return _folderName; } set { _folderName = value; OnPropertyChanged("FolderName"); } }

        private bool _isExpanded = true;
        public bool IsExpanded { get { return _isExpanded; } set { _isExpanded = value; OnPropertyChanged("IsExpanded"); OnPropertyChanged("ExpandIcon"); } }

        public string ExpandIcon => IsExpanded ? "▼" : "▶";

        public ObservableCollection<BrowserTab> Tabs { get; set; } = new ObservableCollection<BrowserTab>();

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
    }

    public class BookmarkItem
    {
        public string Title { get; set; }
        public string Url { get; set; }
        public string FaviconUrl { get; set; }
    }

    public partial class MainWindow : Window
    {
        public ObservableCollection<object> SidebarItems { get; set; }
        public ObservableCollection<BookmarkItem> Bookmarks { get; set; }
        private BrowserTab CurrentActiveTab;

        private bool _isDragging = false;
        private bool _isContextMenuOpen = false;

        private readonly string SessionFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EvolvereBrowser", "session.txt");
        private readonly string BookmarksFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EvolvereBrowser", "bookmarks.txt");

        public MainWindow()
        {
            InitializeComponent();

            SidebarItems = new ObservableCollection<object>();
            SidebarItemsList.ItemsSource = SidebarItems;

            Bookmarks = new ObservableCollection<BookmarkItem>();
            BookmarksList.ItemsSource = Bookmarks;

            this.PreviewKeyDown += MainWindow_PreviewKeyDown;
            this.PreviewMouseDown += MainWindow_PreviewMouseDown;

            PopupBrowser.RequestHandler = new AdBlockRequestHandler();
            PopupBrowser.DownloadHandler = new EvolvereDownloadHandler();
            PopupBrowser.MenuHandler = new EvolvereContextMenuHandler(u => CreateNewTab(u, null));

            LoadBookmarks();
            LoadLastSession();
        }

        private void MainWindow_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            Point pos = e.GetPosition(Sidebar);
            if (pos.X < 0 || pos.X > Sidebar.ActualWidth || pos.Y < 0 || pos.Y > Sidebar.ActualHeight)
            {
                if (_isContextMenuOpen)
                {
                    _isContextMenuOpen = false;
                    CheckAndCollapse();
                }
            }
        }

        // ========================================== //
        // --- אנימציות וסגירת סרגל הצד --- //
        // ========================================== //
        private void ExpandSidebar()
        {
            Sidebar.BeginAnimation(WidthProperty, new DoubleAnimation(200, TimeSpan.FromSeconds(0.2)));
            SidebarContent.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(0.3)));
        }

        private void CheckAndCollapse()
        {
            Dispatcher.InvokeAsync(() => {
                if (_isDragging || _isContextMenuOpen) return;

                Point mousePos = Mouse.GetPosition(Sidebar);
                if (mousePos.X >= 0 && mousePos.X <= Sidebar.ActualWidth &&
                    mousePos.Y >= 0 && mousePos.Y <= Sidebar.ActualHeight)
                {
                    return;
                }

                Sidebar.BeginAnimation(WidthProperty, new DoubleAnimation(15, TimeSpan.FromSeconds(0.2)));
                SidebarContent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.1)));
            }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        private void Sidebar_MouseEnter(object sender, MouseEventArgs e) => ExpandSidebar();
        private void Sidebar_MouseLeave(object sender, MouseEventArgs e) => CheckAndCollapse();

        private void Sidebar_ContextMenuOpening(object sender, ContextMenuEventArgs e) => _isContextMenuOpen = true;
        private void Sidebar_ContextMenuClosing(object sender, ContextMenuEventArgs e)
        {
            _isContextMenuOpen = false;
            CheckAndCollapse();
        }

        private List<BrowserTab> GetAllTabs()
        {
            var list = new List<BrowserTab>();
            foreach (var item in SidebarItems)
            {
                if (item is BrowserTab t) list.Add(t);
                else if (item is TabFolder f) list.AddRange(f.Tabs);
            }
            return list;
        }

        // ========================================== //
        // --- מנגנון Drag and Drop --- //
        // ========================================== //
        private Point _startPoint;

        private void Item_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _startPoint = e.GetPosition(null);
        }

        private void Item_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed && !_isDragging)
            {
                Point mousePos = e.GetPosition(null);
                Vector diff = _startPoint - mousePos;

                if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
                    Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
                {
                    var btn = sender as FrameworkElement;
                    if (btn?.DataContext != null)
                    {
                        if (Mouse.Captured == btn)
                        {
                            btn.ReleaseMouseCapture();
                        }

                        try
                        {
                            _isDragging = true;
                            DragDrop.DoDragDrop(btn, new DataObject("SidebarItem", btn.DataContext), DragDropEffects.Move);
                        }
                        finally
                        {
                            _isDragging = false;
                            CheckAndCollapse();
                        }
                    }
                }
            }
        }

        private void Item_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent("SidebarItem"))
            {
                object source = e.Data.GetData("SidebarItem");
                object target = (sender as FrameworkElement)?.DataContext;

                if (source != null && target != null && source != target)
                {
                    // התיקון: מבצע את העברת הנתונים רק אחרי שהגרפיקה של הגרירה התנקתה לחלוטין
                    Dispatcher.InvokeAsync(() => {
                        MoveItem(source, target);
                    }, System.Windows.Threading.DispatcherPriority.Background);
                }
            }
        }

        private void MoveItem(object source, object target)
        {
            if (source is BrowserTab sTab && target is TabFolder tFolder)
            {
                RemoveItemFromCurrentLocation(sTab);
                tFolder.Tabs.Add(sTab);
                tFolder.IsExpanded = true;
                SaveCurrentSession();
                return;
            }

            RemoveItemFromCurrentLocation(source);

            if (SidebarItems.Contains(target))
            {
                SidebarItems.Insert(SidebarItems.IndexOf(target), source);
            }
            else
            {
                foreach (var f in SidebarItems.OfType<TabFolder>())
                {
                    if (f.Tabs.Contains(target as BrowserTab))
                    {
                        if (source is BrowserTab tabSrc)
                        {
                            f.Tabs.Insert(f.Tabs.IndexOf(target as BrowserTab), tabSrc);
                        }
                        break;
                    }
                }
            }
            SaveCurrentSession();
        }

        private void RemoveItemFromCurrentLocation(object item)
        {
            if (SidebarItems.Contains(item)) SidebarItems.Remove(item);
            else if (item is BrowserTab tab)
            {
                foreach (var f in SidebarItems.OfType<TabFolder>())
                {
                    if (f.Tabs.Contains(tab)) { f.Tabs.Remove(tab); break; }
                }
            }
        }

        // --- ניהול תיקיות --- //
        private void AddToNewFolder_Click(object sender, RoutedEventArgs e)
        {
            _isContextMenuOpen = false;
            if (sender is MenuItem mi && mi.DataContext is BrowserTab tab)
            {
                RemoveItemFromCurrentLocation(tab);
                var folder = new TabFolder { FolderName = "New Folder" };
                folder.Tabs.Add(tab);
                SidebarItems.Insert(0, folder);
                SaveCurrentSession();
            }
            CheckAndCollapse();
        }

        private void RemoveFromFolder_Click(object sender, RoutedEventArgs e)
        {
            _isContextMenuOpen = false;
            if (sender is MenuItem mi && mi.DataContext is BrowserTab tab)
            {
                RemoveItemFromCurrentLocation(tab);
                SidebarItems.Add(tab);
                SaveCurrentSession();
            }
            CheckAndCollapse();
        }

        private void ToggleFolder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is TabFolder folder)
            {
                folder.IsExpanded = !folder.IsExpanded;
                SaveCurrentSession();
            }
        }

        private void DeleteFolder_Click(object sender, RoutedEventArgs e)
        {
            _isContextMenuOpen = false;
            if (sender is MenuItem mi && mi.DataContext is TabFolder folder)
            {
                foreach (var t in folder.Tabs.ToList()) SidebarItems.Add(t);
                SidebarItems.Remove(folder);
                SaveCurrentSession();
            }
            CheckAndCollapse();
        }

        private void DeleteFolderAndTabs_Click(object sender, RoutedEventArgs e)
        {
            _isContextMenuOpen = false;
            if (sender is MenuItem mi && mi.DataContext is TabFolder folder)
            {
                foreach (var t in folder.Tabs.ToList())
                {
                    CloseTab(t);
                }
                SidebarItems.Remove(folder);
                SaveCurrentSession();
            }
            CheckAndCollapse();
        }

        private void RenameFolder_Click(object sender, RoutedEventArgs e)
        {
            _isContextMenuOpen = false;
            if (sender is MenuItem mi && mi.DataContext is TabFolder folder)
            {
                string newName = PromptForInput("Rename Folder", folder.FolderName);
                if (!string.IsNullOrWhiteSpace(newName))
                {
                    folder.FolderName = newName;
                    SaveCurrentSession();
                }
            }
            CheckAndCollapse();
        }

        private string PromptForInput(string title, string defaultText)
        {
            Window prompt = new Window() { Width = 350, Height = 140, Title = title, WindowStartupLocation = WindowStartupLocation.CenterScreen, ResizeMode = ResizeMode.NoResize, Background = System.Windows.Media.Brushes.White, Topmost = true };
            StackPanel stack = new StackPanel() { Margin = new Thickness(20) };
            TextBox tb = new TextBox() { Text = defaultText, FontSize = 14, Margin = new Thickness(0, 0, 0, 15) };
            Button btn = new Button() { Content = "Save", Width = 80, Height = 30, HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.Hand };
            btn.Click += (s, ev) => { prompt.DialogResult = true; prompt.Close(); };
            tb.KeyDown += (s, ev) => { if (ev.Key == Key.Enter) { prompt.DialogResult = true; prompt.Close(); } };
            stack.Children.Add(tb); stack.Children.Add(btn); prompt.Content = stack;
            tb.Focus(); tb.SelectAll();
            return prompt.ShowDialog() == true ? tb.Text : null;
        }

        // --- שחזור סשן וטעינה --- //
        private void LoadLastSession()
        {
            bool loadedAny = false;
            try
            {
                if (File.Exists(SessionFilePath))
                {
                    var lines = File.ReadAllLines(SessionFilePath).Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
                    TabFolder currentFolder = null;
                    foreach (var line in lines)
                    {
                        if (line.StartsWith("[FOLDER]|"))
                        {
                            var parts = line.Split('|');
                            currentFolder = new TabFolder { FolderName = parts[1], IsExpanded = parts.Length > 2 ? bool.Parse(parts[2]) : true };
                            SidebarItems.Add(currentFolder);
                        }
                        else if (line == "[ENDFOLDER]") currentFolder = null;
                        else { CreateNewTab(line, currentFolder); loadedAny = true; }
                    }
                }
            }
            catch { }
            if (!loadedAny) CreateNewTab("https://www.google.com/?hl=en");
        }

        private void SaveCurrentSession()
        {
            try
            {
                string dir = Path.GetDirectoryName(SessionFilePath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                List<string> lines = new List<string>();
                foreach (var item in SidebarItems)
                {
                    if (item is BrowserTab tab) lines.Add(tab.Browser.Address);
                    else if (item is TabFolder folder)
                    {
                        lines.Add($"[FOLDER]|{folder.FolderName}|{folder.IsExpanded}");
                        foreach (var ft in folder.Tabs) lines.Add(ft.Browser.Address);
                        lines.Add("[ENDFOLDER]");
                    }
                }
                File.WriteAllLines(SessionFilePath, lines);
            }
            catch { }
        }

        private void CreateNewTab(string url, TabFolder targetFolder = null)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            var newBrowser = new ChromiumWebBrowser { Address = url };
            newBrowser.RequestHandler = new AdBlockRequestHandler();
            newBrowser.DownloadHandler = new EvolvereDownloadHandler();
            newBrowser.MenuHandler = new EvolvereContextMenuHandler(u => CreateNewTab(u, null));
            newBrowser.JavascriptMessageReceived += Browser_JavascriptMessageReceived;
            newBrowser.FrameLoadEnd += Browser_FrameLoadEnd;
            newBrowser.TitleChanged += Browser_TitleChanged;
            newBrowser.AddressChanged += Browser_AddressChanged;

            BrowserContainer.Children.Add(newBrowser);
            var newTab = new BrowserTab { Title = "Loading...", FaviconUrl = "https://www.google.com/s2/favicons?sz=32&domain=" + (Uri.TryCreate(url, UriKind.Absolute, out Uri res) ? res.Host : "google.com"), Browser = newBrowser };

            if (targetFolder != null) targetFolder.Tabs.Add(newTab);
            else SidebarItems.Add(newTab);

            SwitchToTab(newTab);
            SaveCurrentSession();
        }

        private void SwitchToTab(BrowserTab tab)
        {
            if (tab == null) return;
            foreach (var t in GetAllTabs()) t.Browser.Visibility = (t == tab) ? Visibility.Visible : Visibility.Collapsed;
            CurrentActiveTab = tab;
        }

        private void CloseTab(BrowserTab tab)
        {
            BrowserContainer.Children.Remove(tab.Browser);
            tab.Browser.Dispose();

            RemoveItemFromCurrentLocation(tab);

            var allTabs = GetAllTabs();
            if (CurrentActiveTab == tab && allTabs.Count > 0) SwitchToTab(allTabs.Last());
            else if (allTabs.Count == 0) CreateNewTab("https://www.google.com/?hl=en");
            SaveCurrentSession();
        }

        private void TabButton_Click(object sender, RoutedEventArgs e) { if (sender is Button b && b.DataContext is BrowserTab t) SwitchToTab(t); }
        private void CloseTab_Click(object sender, RoutedEventArgs e) { e.Handled = true; if (sender is Button b && b.DataContext is BrowserTab t) CloseTab(t); }

        private void CycleTabs(int direction)
        {
            var allTabs = GetAllTabs();
            if (allTabs.Count <= 1) return;
            int currentIndex = allTabs.IndexOf(CurrentActiveTab);
            int nextIndex = (currentIndex + direction + allTabs.Count) % allTabs.Count;
            SwitchToTab(allTabs[nextIndex]);
        }

        // --- מועדפים ושאר הפונקציות --- //
        private void LoadBookmarks() { try { if (File.Exists(BookmarksFilePath)) { var lines = File.ReadAllLines(BookmarksFilePath); foreach (var line in lines) { var parts = line.Split('|'); if (parts.Length >= 2) { string url = parts[0]; Bookmarks.Add(new BookmarkItem { Url = url, Title = parts[1], FaviconUrl = "https://www.google.com/s2/favicons?sz=32&domain=" + (Uri.TryCreate(url, UriKind.Absolute, out Uri res) ? res.Host : "google.com") }); } } } } catch { } }
        private void SaveBookmarks() { try { string dir = Path.GetDirectoryName(BookmarksFilePath); if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); File.WriteAllLines(BookmarksFilePath, Bookmarks.Select(b => $"{b.Url}|{b.Title}")); } catch { } }
        private void AddBookmark(string url, string title) { if (string.IsNullOrEmpty(url) || Bookmarks.Any(b => b.Url == url)) return; Bookmarks.Add(new BookmarkItem { Url = url, Title = string.IsNullOrEmpty(title) ? url : title, FaviconUrl = "https://www.google.com/s2/favicons?sz=32&domain=" + (Uri.TryCreate(url, UriKind.Absolute, out Uri res) ? res.Host : "google.com") }); SaveBookmarks(); }
        private void BookmarkTab_Click(object sender, RoutedEventArgs e) { if (sender is MenuItem mi && mi.DataContext is BrowserTab tab) AddBookmark(tab.Browser.Address, tab.Title); }
        private void BookmarkButton_Click(object sender, RoutedEventArgs e) { if (sender is FrameworkElement el && el.DataContext is BookmarkItem bm) CreateNewTab(bm.Url); }
        private void RemoveBookmark_Click(object sender, RoutedEventArgs e) { e.Handled = true; BookmarkItem item = null; if (sender is Button btn && btn.DataContext is BookmarkItem) item = btn.DataContext as BookmarkItem; else if (sender is MenuItem mi && mi.DataContext is BookmarkItem) item = mi.DataContext as BookmarkItem; if (item != null) { Bookmarks.Remove(item); SaveBookmarks(); } }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e) { bool isCtrlDown = Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl); bool isShiftDown = Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift); if (isCtrlDown) { switch (e.Key) { case Key.T: e.Handled = true; ShowSearchBar(); break; case Key.W: e.Handled = true; if (CurrentActiveTab != null) CloseTab(CurrentActiveTab); break; case Key.L: e.Handled = true; ShowSearchBar(); break; case Key.Tab: e.Handled = true; CycleTabs(isShiftDown ? -1 : 1); break; case Key.D: e.Handled = true; if (CurrentActiveTab != null) AddBookmark(CurrentActiveTab.Browser.Address, CurrentActiveTab.Title); break; } } }
        private void ShowSearchBar() { BackdropDimmer.Visibility = Visibility.Visible; BackdropDimmer.BeginAnimation(OpacityProperty, new DoubleAnimation(0.5, TimeSpan.FromSeconds(0.3))); SearchBarContainer.Visibility = Visibility.Visible; SearchInput.Text = ""; SearchInput.Focus(); }
        private void HideSearchBar() { var undim = new DoubleAnimation(0, TimeSpan.FromSeconds(0.2)); undim.Completed += (s, _) => BackdropDimmer.Visibility = Visibility.Collapsed; BackdropDimmer.BeginAnimation(OpacityProperty, undim); SearchBarContainer.Visibility = Visibility.Collapsed; }
        private void CloseSearchButton_Click(object sender, RoutedEventArgs e) => HideSearchBar();
        private void BackdropDimmer_MouseDown(object sender, MouseButtonEventArgs e) => HideSearchBar();
        private void SearchInput_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { string q = SearchInput.Text.Trim(); if (!string.IsNullOrEmpty(q)) { string url = (q.Contains(".") && !q.Contains(" ")) ? (q.StartsWith("http") ? q : "https://" + q) : "https://www.google.com/search?q=" + Uri.EscapeDataString(q); CreateNewTab(url); HideSearchBar(); } } else if (e.Key == Key.Escape) HideSearchBar(); }
        private void BackButton_Click(object sender, RoutedEventArgs e) { if (CurrentActiveTab?.Browser.CanGoBack == true) CurrentActiveTab.Browser.Back(); }
        private void ForwardButton_Click(object sender, RoutedEventArgs e) { if (CurrentActiveTab?.Browser.CanGoForward == true) CurrentActiveTab.Browser.Forward(); }
        private void RefreshButton_Click(object sender, RoutedEventArgs e) { CurrentActiveTab?.Browser.Reload(); }
        private void Browser_TitleChanged(object sender, DependencyPropertyChangedEventArgs e) { var b = sender as ChromiumWebBrowser; Dispatcher.Invoke(() => { var t = GetAllTabs().FirstOrDefault(x => x.Browser == b); if (t != null) t.Title = e.NewValue?.ToString(); }); }
        private void Browser_AddressChanged(object sender, DependencyPropertyChangedEventArgs e) { var b = sender as ChromiumWebBrowser; Dispatcher.Invoke(() => { var t = GetAllTabs().FirstOrDefault(x => x.Browser == b); if (t != null && Uri.TryCreate(e.NewValue?.ToString(), UriKind.Absolute, out Uri u)) { t.FaviconUrl = "https://www.google.com/s2/favicons?sz=32&domain=" + u.Host; SaveCurrentSession(); } }); }
        private void Browser_FrameLoadEnd(object sender, FrameLoadEndEventArgs e) { if (e.Frame.IsMain) { string script = @"(function() { if (window.__evolvereInjected) return; window.__evolvereInjected = true; function findLinkInPath(event) { let path = event.composedPath(); for (let i = 0; i < path.length; i++) { let el = path[i]; if (el.tagName === 'A' && el.href) return el; } return null; } document.addEventListener('click', function(e) { if (e.altKey) { let link = findLinkInPath(e); if (link) { e.preventDefault(); e.stopPropagation(); e.stopImmediatePropagation(); CefSharp.PostMessage(link.href); } } }, true); document.addEventListener('keydown', function(e) { if (e.altKey && e.key === 'Enter') { let activeEl = document.activeElement; let link = (activeEl && activeEl.tagName === 'A' && activeEl.href) ? activeEl : (activeEl ? activeEl.querySelector('a') : null); if (link && link.href) { e.preventDefault(); e.stopPropagation(); e.stopImmediatePropagation(); CefSharp.PostMessage(link.href); } } }, true); })();"; e.Frame.ExecuteJavaScriptAsync(script); } }
        private void Browser_JavascriptMessageReceived(object sender, JavascriptMessageReceivedEventArgs e) { string url = e.Message.ToString(); Dispatcher.Invoke(() => { if (!string.IsNullOrEmpty(url)) { PopupBrowser.Address = url; PopupContainer.Visibility = Visibility.Visible; PopupContainer.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(0.2))); } }); }
        private void ClosePopup_MouseDown(object sender, MouseButtonEventArgs e) { var anim = new DoubleAnimation(0, TimeSpan.FromSeconds(0.2)); anim.Completed += (s, ev) => { PopupContainer.Visibility = Visibility.Collapsed; PopupBrowser.Address = "about:blank"; }; PopupContainer.BeginAnimation(OpacityProperty, anim); }
        private void NewTabButton_Click(object sender, RoutedEventArgs e) => ShowSearchBar();
        private void CopyUrl_Click(object sender, RoutedEventArgs e) { if (sender is MenuItem mi && mi.DataContext is BrowserTab t) Clipboard.SetText(t.Browser.Address); }
        private void ShareUrl_Click(object sender, RoutedEventArgs e) { if (sender is MenuItem mi && mi.DataContext is BrowserTab t) Clipboard.SetText("Check this out: " + t.Browser.Address); }
    }

    public class EvolvereContextMenuHandler : IContextMenuHandler
    {
        private Action<string> _newTab;
        public EvolvereContextMenuHandler(Action<string> nt) => _newTab = nt;
        public void OnBeforeContextMenu(IWebBrowser b, IBrowser br, IFrame f, IContextMenuParams p, IMenuModel m) { m.Clear(); string l = string.IsNullOrEmpty(p.LinkUrl) ? p.UnfilteredLinkUrl : p.LinkUrl; if (!string.IsNullOrEmpty(l)) { m.AddItem((CefMenuCommand)26501, "Open in new tab"); m.AddItem((CefMenuCommand)26502, "Copy link address"); m.AddSeparator(); } m.AddItem(CefMenuCommand.Back, "Back"); m.AddItem(CefMenuCommand.Forward, "Forward"); m.AddItem(CefMenuCommand.Reload, "Refresh"); }
        public bool OnContextMenuCommand(IWebBrowser b, IBrowser br, IFrame f, IContextMenuParams p, CefMenuCommand c, CefEventFlags ev) { string l = string.IsNullOrEmpty(p.LinkUrl) ? p.UnfilteredLinkUrl : p.LinkUrl; if (c == (CefMenuCommand)26501) { Application.Current.Dispatcher.Invoke(() => _newTab(l)); return true; } if (c == (CefMenuCommand)26502) { Application.Current.Dispatcher.Invoke(() => Clipboard.SetText(l)); return true; } return false; }
        public void OnContextMenuDismissed(IWebBrowser b, IBrowser br, IFrame f) { }
        public bool RunContextMenu(IWebBrowser b, IBrowser br, IFrame f, IContextMenuParams p, IMenuModel m, IRunContextMenuCallback c) => false;
    }

    public class EvolvereDownloadHandler : IDownloadHandler
    {
        public bool CanDownload(IWebBrowser b, IBrowser br, string u, string m) => true;
        public bool OnBeforeDownload(IWebBrowser b, IBrowser br, DownloadItem d, IBeforeDownloadCallback c) { if (!c.IsDisposed) { using (c) { string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", d.SuggestedFileName); c.Continue(path, false); } } return true; }
        public void OnDownloadUpdated(IWebBrowser b, IBrowser br, DownloadItem d, IDownloadItemCallback c) { if (d.IsComplete) MessageBox.Show("Download Complete: " + d.SuggestedFileName); }
    }

    public class AdBlockRequestHandler : RequestHandler { protected override IResourceRequestHandler GetResourceRequestHandler(IWebBrowser b, IBrowser br, IFrame f, IRequest r, bool isNav, bool isDown, string init, ref bool disable) => new AdBlockResourceRequestHandler(); }
    public class AdBlockResourceRequestHandler : ResourceRequestHandler
    {
        private List<string> _blocked = new List<string> { "doubleclick.net", "google-analytics.com", "googlesyndication.com", "taboola.com", "outbrain.com" };
        protected override CefReturnValue OnBeforeResourceLoad(IWebBrowser b, IBrowser br, IFrame f, IRequest r, IRequestCallback c) { if (Uri.TryCreate(r.Url, UriKind.Absolute, out Uri u)) { if (_blocked.Any(d => u.Host.Contains(d))) return CefReturnValue.Cancel; } return CefReturnValue.Continue; }
    }
}