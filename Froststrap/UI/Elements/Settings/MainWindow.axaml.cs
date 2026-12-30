// SPDX-FileCopyrightText: 2026 Froststrap
//
// SPDX-License-Identifier: MPL-2.0

using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using Froststrap.UI.Elements.Controls;
using Froststrap.UI.Utility;
using Froststrap.UI.ViewModels.Settings;
using Froststrap.UI.ViewModels.Settings.Mods;
using LucideAvalonia.Enum;
using System.ComponentModel;

namespace Froststrap.UI.Elements.Settings
{
    internal partial class MainWindow : Base.AvaloniaWindow
    {
        protected override bool ApplyTopPadding => false;
        public static MainWindow? Instance { get; private set; }

        public static WindowNotificationManager? NotificationManager { get; private set; }

        private static Models.Persistable.WindowState State => App.State.Prop.SettingsWindow;
        private readonly MainWindowViewModel? _viewModel;

        public NextAction CloseAction => _viewModel?.CloseAction ?? NextAction.Terminate;
        private readonly HashSet<string> _indexedPageTags = [];
        private readonly SearchIndexBuilder _searchIndexBuilder = new();
        private bool _isIndexingAllPagesStarted;

        private readonly Random _halloweenRandom = new();
        private readonly List<HalloweenParticle> _halloweenParticles = [];
        private DispatcherTimer? _halloweenTimer;
        private DateTime _halloweenLastTick;
        private DateTime _halloweenLastSpawn;

        private sealed class HalloweenParticle
        {
            public double FallSpeed { get; init; }
            public required Control Visual { get; init; }
            public required RotateTransform Rotation { get; init; }
            public double X { get; set; }
            public double BaseY { get; init; }
            public double Velocity { get; init; }
            public double Age { get; set; }
            public double Lifetime { get; init; }
            public double BobAmount { get; init; }
            public double BobSpeed { get; init; }
            public double RotationBase { get; init; }
        }

        private const double NotificationHeight = 80;
        private const double NotificationSpacing = 15;
        private const double NotificationSlideDistance = 500;
        private const int MaxVisibleNotifications = 3;
        private readonly List<NotificationEntry> _notifications = [];
        private sealed class NotificationEntry
        {
            public required Border Element { get; init; }
            public required TranslateTransform Transform { get; init; }
            public CancellationTokenSource? TimeoutCts { get; set; }
        }

        public MainWindow()
        {
            Instance = this;
            InitializeComponent();

            // The title bar is extended into the window, so on macOS the close/minimize/zoom buttons sit
            // on top of whatever is in the top-left corner. Move the search box below them.
            if (OperatingSystem.IsMacOS())
                SearchHost.Margin = new Thickness(10, 40, 10, 4);
        }

        public MainWindow(bool showAlreadyRunningWarning) : this()
        {
            _viewModel = new MainWindowViewModel();
            DataContext = _viewModel;

            _viewModel.RequestSaveNoticeEvent += (_, _) => ShowSaveNotification();
            _viewModel.RequestCloseWindowEvent += (_, _) => Close();
            _viewModel.SearchBar.SearchResultSelected += (_, item) => OnSearchResultSelected(item);

            var overlay = this.FindControl<SearchDialog>("SearchOverlay");
            if (overlay != null)
            {
                overlay.Subscribe(_viewModel.SearchBar);
                overlay.Dismissed += (_, _) => overlay.Hide();
            }

            App.Logger.Debug("Initializing settings window");

            if (showAlreadyRunningWarning)
                ShowAlreadyRunningNotification();

            gbs.Opacity = _viewModel.GBSEnabled ? 1 : 0.5;
            gbs.IsEnabled = _viewModel.GBSEnabled;

            LoadState();


            // Leafstrap releases do not display Froststrap's remotely managed announcement banner.
            AlertBar.IsOpen = false;

            _viewModel.PropertyChanged += OnViewModelPropertyChanged;

            this.Closing += MainWindow_Closing;
            this.Closed += MainWindow_Closed;

            StartHalloweenOverlay();

            UpdatePageView(_viewModel.CurrentPage);

            Dispatcher.UIThread.Post(() =>
            {
                UpdateSelectedNavigationViewItem(_viewModel.SelectedPage);
            }, DispatcherPriority.Loaded);
        }

        protected override async void OnOpened(EventArgs e)
        {
            base.OnOpened(e);

            NotificationManager = new WindowNotificationManager(TopLevel.GetTopLevel(this))
            {
                Position = NotificationPosition.TopRight,
                MaxItems = 3
            };
        }

        public void StartIndexingAllPagesIfNeeded()
        {
            if (_isIndexingAllPagesStarted) return;
            _isIndexingAllPagesStarted = true;
            _ = IndexMissingPagesAsync();
        }

        private void TitleBarGrid_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            this.BeginMoveDrag(e);
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_viewModel == null) return;

            if (e.PropertyName == nameof(MainWindowViewModel.CurrentPage))
            {
                UpdatePageView(_viewModel.CurrentPage);
            }
            else if (e.PropertyName == nameof(MainWindowViewModel.SelectedPage))
            {
                UpdateSelectedNavigationViewItem(_viewModel.SelectedPage);
            }
        }

        private SearchBarItem? _pendingSearchScrollItem;

        private void OnSearchResultSelected(SearchBarItem item)
        {
            this.FindControl<SearchDialog>("SearchOverlay")?.Hide();

            _pendingSearchScrollItem = item;

            if (_viewModel?.SelectedPage != item.PageTag)
            {
                SaveCurrentPage();

                var action = GetNavigationAction(item.PageTag ?? "");
                action?.Invoke();
            }
            else
            {
                ScrollToSearchItem(item);
            }
        }

        private Action? GetNavigationAction(string pageTag)
        {
            return pageTag switch
            {
                "integrations" => () => _viewModel?.NavigateToIntegrationsCommand.Execute(null),
                "behaviour" => () => _viewModel?.NavigateToBehaviourCommand.Execute(null),
                "linuxsettings" => () => _viewModel?.NavigateToLinuxSettingsCommand.Execute(null),
                "mods" => () => _viewModel?.NavigateToModsCommand.Execute(null),
                "presetmods" => () => _viewModel?.NavigateToPresetModsCommand.Execute(null),
                "fastflags" => () => _viewModel?.NavigateToFastFlagsCommand.Execute(null),
                "appearance" => () => _viewModel?.NavigateToAppearanceCommand.Execute(null),
                "regionselector" => () => _viewModel?.NavigateToRegionSelectorCommand.Execute(null),
                "globalsettings" => () => _viewModel?.NavigateToGlobalSettingsCommand.Execute(null),
                "shortcuts" => () => _viewModel?.NavigateToShortcutsCommand.Execute(null),
                "quickplay" => () => _viewModel?.NavigateToQuickPlayCommand.Execute(null),
                "channels" => () => _viewModel?.NavigateToChannelsCommand.Execute(null),
                _ => null
            };
        }

        private readonly Dictionary<string, (string Title, LucideIconNames Icon)> _pageInfo = new()
        {
            ["integrations"] = (Strings.Menu_Integrations_Title, LucideIconNames.Plus),
            ["behaviour"] = (Strings.Menu_Behaviour_Title, LucideIconNames.Play),
            ["linuxsettings"] = (Strings.Menu_LinuxSettings_Title, LucideIconNames.Settings),
            ["mods"] = (Strings.Menu_Mods_Title, LucideIconNames.Wrench),
            ["fastflags"] = (Strings.Menu_FastFlags_Title, LucideIconNames.Flag),
            ["appearance"] = (Strings.Menu_Appearance_Title, LucideIconNames.Palette),
            ["globalsettings"] = ("Roblox Settings", LucideIconNames.Settings),
            ["shortcuts"] = (Strings.Common_Shortcuts, LucideIconNames.Link2),
            ["channels"] = (Strings.Common_Deployment, LucideIconNames.HardDriveUpload)
        };

        private void UpdatePageView(object? viewModel)
        {
            SaveCurrentPage();

            var pageControl = this.FindControl<TransitioningContentControl>("PageContentControl");
            if (pageControl == null || viewModel == null) return;

            string pageTag = _viewModel?.SelectedPage ?? "";
            Control? view = ResolveViewForViewModel(viewModel);
            if (view == null) return;

            if (view.DataContext == viewModel) return;

            view.DataContext = viewModel;
            pageControl.Content = view;

            Dispatcher.UIThread.Post(() =>
            {
                if (!string.IsNullOrEmpty(pageTag) && _pageInfo.TryGetValue(pageTag, out var info)
                    && !_indexedPageTags.Contains(pageTag))
                {
                    IndexPage(view, pageTag, info.Title, info.Icon);
                    _indexedPageTags.Add(pageTag);
                }

                if (_pendingSearchScrollItem != null)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        ScrollToSearchItem(_pendingSearchScrollItem);
                        _pendingSearchScrollItem = null;
                    }, DispatcherPriority.Render);
                }
            }, DispatcherPriority.Background);
        }

        private void NavView_ItemInvoked(object? sender, FANavigationViewItemInvokedEventArgs e)
        {
            if (e.InvokedItemContainer is FANavigationViewItem navItem && navItem.Tag is string tag)
            {
                if (tag == "about")
                {
                    _viewModel?.OpenAboutCommand.Execute(null);
                    return;
                }

                if (_viewModel != null && _viewModel.SelectedPage == tag)
                {
                    return;
                }

                SaveCurrentPage();

                var action = GetNavigationAction(tag);
                action?.Invoke();
            }
        }

        private void OpenSearchOverlay(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (_viewModel == null) return;

            StartIndexingAllPagesIfNeeded();

            this.FindControl<SearchDialog>("SearchOverlay")?.Show();
        }

        private void SettingsSearch_TextChanged(object? sender, Avalonia.Controls.TextChangedEventArgs e)
        {
            if (_viewModel == null)
                return;

            // Build the same global settings index used by the full search dialog,
            // then let the compact Windows-style box display its inline results.
            if (!string.IsNullOrWhiteSpace(_viewModel.SearchBar.SearchQuery))
                StartIndexingAllPagesIfNeeded();
        }

        private void UpdateSelectedNavigationViewItem(string selectedPage)
        {
            var navView = this.FindControl<FANavigationView>("NavView");
            if (navView == null) return;

            foreach (var item in navView.MenuItems)
            {
                if (item is FANavigationViewItem navItem && navItem.Tag is string tag)
                {
                    if (tag == selectedPage)
                    {
                        navView.SelectedItem = navItem;
                        return;
                    }
                }
            }
            foreach (var item in navView.FooterMenuItems)
            {
                if (item is FANavigationViewItem navItem && navItem.Tag is string tag)
                {
                    if (tag == selectedPage)
                    {
                        navView.SelectedItem = navItem;
                        return;
                    }
                }
            }
        }

        private static Control? ResolveViewForViewModel(object viewModel)
        {
            var viewModelName = viewModel.GetType().Name;
            var viewName = viewModelName.Replace("ViewModel", "", StringComparison.Ordinal);

            var viewTypeNames = new[]
            {
                $"Froststrap.UI.Elements.Settings.Pages.GlobalSettings.{viewName}",
                $"Froststrap.UI.Elements.Settings.Pages.FastFlags.{viewName}",
                $"Froststrap.UI.Elements.Settings.Pages.Mods.{viewName}Page",
                $"Froststrap.UI.Elements.Settings.Pages.{viewName}Page",
                $"Froststrap.UI.Elements.Settings.Pages.{viewName}",
                $"Froststrap.UI.Elements.Settings.{viewName}Page",
                $"Froststrap.UI.Elements.Settings.{viewName}"
            };

            foreach (var viewTypeName in viewTypeNames)
            {
                var viewType = Type.GetType(viewTypeName) ??
                               System.Reflection.Assembly.GetExecutingAssembly().GetType(viewTypeName);

                if (viewType != null && typeof(Control).IsAssignableFrom(viewType))
                {
                    try
                    {
                        return Activator.CreateInstance(viewType) as Control;
                    }
                    catch (Exception ex)
                    {
                        App.Logger.Error($"Failed to create view {viewTypeName}: {ex.Message}");
                    }
                }
            }

            return null;
        }

        public void LoadState()
        {
            var screen = Screens.Primary?.Bounds;
            if (screen != null)
            {
                if (State.Left > screen.Value.Width) State.Left = 0;
                if (State.Top > screen.Value.Height) State.Top = 0;
            }

            if (State.Width > 0) this.Width = State.Width;
            if (State.Height > 0) this.Height = State.Height;

            if (State.Left > 0 && State.Top > 0)
            {
                this.WindowStartupLocation = WindowStartupLocation.Manual;
                this.Position = new PixelPoint((int)State.Left, (int)State.Top);
            }
        }

        private void ShowSaveNotification()
        {
            ShowNotification(
                Strings.Menu_SettingsSaved_Title,
                Strings.Menu_SettingsSaved_Message,
                FAInfoBarSeverity.Success,
                3000);
        }

        private async void ShowAlreadyRunningNotification()
        {
            await Task.Delay(500);
            ShowNotification(
                Strings.Menu_AlreadyRunning_Title,
                Strings.Menu_AlreadyRunning_Caption,
                FAInfoBarSeverity.Warning,
                5000);
        }

        public static void ShowGlobalNotification(string title, string subtitle, FAInfoBarSeverity type, int timeout = 3000, LucideIconNames? icon = null)
        {
            Dispatcher.UIThread.Post(() => Instance?.ShowNotification(title, subtitle, type, timeout, icon));
        }

        public void ShowNotification(string title, string subtitle, FAInfoBarSeverity type, int timeout, LucideIconNames? customIcon = null)
        {
            var notificationPanel = this.FindControl<Panel>("NotificationPanel");
            if (notificationPanel == null) return;

            var iconSymbol = customIcon ?? (type == FAInfoBarSeverity.Success
                ? LucideIconNames.CircleCheck
                : LucideIconNames.TriangleAlert);

            var contentGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                Margin = new Thickness(0)
            };
            var icon = new LucideAvalonia.Lucide
            {
                Icon = type == FAInfoBarSeverity.Success ? LucideIconNames.Check : LucideIconNames.X,
                StrokeBrush = new SolidColorBrush(
                    type == FAInfoBarSeverity.Success
                        ? Color.Parse("#00D084")
                        : Color.Parse("#FFB900")
                ),
                Margin = new Thickness(25, 15, 20, 15),
                FontSize = 20,
                Width = 20,
                Height = 20,
            };
            Grid.SetColumn(icon, 0);
            contentGrid.Children.Add(icon);

            var textPanel = new StackPanel { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Spacing = 2 };
            var titleText = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 16, Margin = new Thickness(0, 2) };
            titleText.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextFillColorPrimaryBrush"));
            var subtitleText = new TextBlock { Text = subtitle, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2) };
            subtitleText.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension("TextFillColorSecondaryBrush"));
            textPanel.Children.Add(titleText);
            textPanel.Children.Add(subtitleText);
            Grid.SetColumn(textPanel, 1);
            contentGrid.Children.Add(textPanel);

            var closeButton = new IconButton
            {
                Icon = LucideIconNames.X,
                IconSize = 12,
                CornerRadius = new CornerRadius(0, 10, 10, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 4, 8, 4),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                Margin = new Thickness(20, 0, 0, 0),
                Width = 50,
            };
            closeButton.Bind(IconButton.ForegroundProperty, new DynamicResourceExtension("TextFillColorSecondaryBrush"));
            Grid.SetColumn(closeButton, 2);
            contentGrid.Children.Add(closeButton);

            var transform = new TranslateTransform(NotificationSlideDistance, 0)
            {
                Transitions =
                [
                    new DoubleTransition { Property = TranslateTransform.XProperty, Duration = TimeSpan.FromMilliseconds(350), Easing = new QuarticEaseOut() },
                    new DoubleTransition { Property = TranslateTransform.YProperty, Duration = TimeSpan.FromMilliseconds(300), Easing = new QuarticEaseOut() }
                ]
            };

            var notification = new Border
            {
                Margin = new Thickness(0, 15, 15, 0),
                MinWidth = 350,
                Height = NotificationHeight,
                CornerRadius = new CornerRadius(10),
                RenderTransform = transform,
                Child = contentGrid,
                BoxShadow = new BoxShadows(new BoxShadow { Blur = 10, OffsetY = 4, Color = Color.Parse("#40000000") }),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top
            };
            notification.Bind(Border.BackgroundProperty, new DynamicResourceExtension("NotificationBackgroundColor"));

            var entry = new NotificationEntry { Element = notification, Transform = transform };

            void Dismiss() => DismissNotification(entry);

            closeButton.Click += (s, e) => { e.Handled = true; Dismiss(); };
            notification.PointerPressed += (s, e) => { if (e.Source is IconButton) return; Dismiss(); };

            _notifications.Insert(0, entry);
            notificationPanel.Children.Add(notification);

            while (_notifications.Count > MaxVisibleNotifications)
                DismissNotification(_notifications[^1]);

            RepositionNotifications();

            var cts = new CancellationTokenSource();
            entry.TimeoutCts = cts;

            Dispatcher.UIThread.InvokeAsync(async () =>
            {
                await Task.Delay(50);
                if (cts.IsCancellationRequested) return;
                transform.X = 0;

                await Task.Delay(timeout);
                if (!cts.IsCancellationRequested)
                    Dismiss();
            });
        }

        private async void DismissNotification(NotificationEntry entry)
        {
            if (!_notifications.Remove(entry)) return;

            entry.TimeoutCts?.Cancel();
            RepositionNotifications();

            entry.Transform.X = NotificationSlideDistance;
            await Task.Delay(350);

            var notificationPanel = this.FindControl<Panel>("NotificationPanel");
            if (notificationPanel != null && notificationPanel.Children.Contains(entry.Element))
                notificationPanel.Children.Remove(entry.Element);
        }

        private void RepositionNotifications()
        {
            for (var i = 0; i < _notifications.Count; i++)
                _notifications[i].Transform.Y = i * (NotificationHeight + NotificationSpacing);
        }

        public void ShowLoading(string message = "Loading...")
        {
            var loadingOverlay = this.FindControl<Grid>("LoadingOverlay");
            var loadingText = this.FindControl<TextBlock>("LoadingOverlayText");

            if (loadingOverlay != null && loadingText != null)
            {
                loadingText.Text = message;
                loadingOverlay.IsVisible = true;
            }
        }

        public void HideLoading()
        {
            var loadingOverlay = this.FindControl<Grid>("LoadingOverlay");
            loadingOverlay?.IsVisible = false;
        }

        private async Task IndexMissingPagesAsync()
        {
            if (_viewModel == null) return;

            var allPageTags = new List<string>
            {
                "integrations",
                "behaviour",
                "channels",
                "mods",
                "appearance",
                "fastflags",
                "globalsettings",
                "regionselector",
                "shortcuts"
            };

            if (OperatingSystem.IsLinux())
                allPageTags.Add("linuxsettings");

            if (!_viewModel.GBSEnabled)
                allPageTags.Remove("globalsettings");

            var pagesToIndex = allPageTags.Where(tag => !_indexedPageTags.Contains(tag)).ToList();
            if (pagesToIndex.Count == 0) return;

            Dispatcher.UIThread.Post(() => _viewModel.SearchBar.IsIndexing = true);

            var stagingArea = this.FindControl<Border>("OffscreenIndexingCanvas");
            if (stagingArea == null)
            {
                App.Logger.Error("OffscreenIndexingCanvas not found");
                Dispatcher.UIThread.Post(() => _viewModel.SearchBar.IsIndexing = false);
                return;
            }

            stagingArea.IsVisible = true;

            try
            {
                foreach (var pageTag in pagesToIndex)
                {
                    try
                    {
                        object? vm = pageTag switch
                        {
                            "integrations" => new IntegrationsViewModel(),
                            "behaviour" => new BehaviourViewModel(),
                            "linuxsettings" => new LinuxSettingsViewModel(),
                            "mods" => new ModsViewModel(),
                            "fastflags" => new FastFlagsViewModel(),
                            "appearance" => new AppearanceViewModel(),
                            "globalsettings" => new GlobalSettingsViewModel(),
                            "regionselector" => new RegionSelectorViewModel(),
                            "shortcuts" => new ShortcutsViewModel(),
                            "channels" => new ChannelViewModel(),
                            _ => null
                        };

                        if (vm == null) continue;

                        var view = ResolveViewForViewModel(vm);
                        if (view == null) continue;

                        view.DataContext = vm;

                        var container = new Border { Child = view };
                        stagingArea.Child = container;

                        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
                        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

                        var (title, icon) = _pageInfo[pageTag];
                        IndexPage(view, pageTag, title, icon);
                        _indexedPageTags.Add(pageTag);

                        container.Child = null;
                        stagingArea.Child = null;
                        view.DataContext = null;
                        stagingArea.UpdateLayout();
                        await Task.Delay(30);
                    }
                    catch (Exception ex)
                    {
                        App.Logger.Error($"Error indexing {pageTag}: {ex.Message}");
                    }
                }
            }
            finally
            {
                stagingArea.IsVisible = false;
                Dispatcher.UIThread.Post(() =>
                {
                    _viewModel.SearchBar.IsIndexing = false;
                    _viewModel.SearchBar.RefreshSearchResults();
                });
            }
        }

        private void IndexPage(Control pageView, string pageTag, string pageTitle, LucideIconNames pageIcon)
        {
            if (_viewModel == null) return;

            try
            {
                var addedItems = _searchIndexBuilder.ScanRenderedPageForElements(pageView, pageTag);

                if (addedItems.Count > 0)
                {
                    var navAction = GetNavigationAction(pageTag);
                    foreach (var item in addedItems)
                    {
                        item.PageName = pageTitle;
                        item.IconSymbol = pageIcon;
                        if (navAction != null)
                            item.NavigateAction = navAction;
                    }

                    var hiddenControlHeaders = pageView.GetVisualDescendants()
                        .Where(c => !c.IsVisible)
                        .Select(c =>
                        {
                            if (c is OptionControl oc) return oc.Header?.ToString();
                            if (c is CardExpander ce) return ce.Header?.ToString();
                            if (c is CardAction ca) return ca.Header?.ToString();
                            if (c is TextBlock tb) return tb.Text;
                            return null;
                        })
                        .Where(name => !string.IsNullOrEmpty(name))
                        .ToHashSet();

                    var filteredItems = addedItems
                        .Where(item => !hiddenControlHeaders.Contains(item.DisplayName))
                        .ToList();

                    if (filteredItems.Count > 0)
                    {
                        var currentIndex = _viewModel.SearchBar.GetSearchIndex();
                        currentIndex.AddRange(filteredItems);
                    }
                }
            }
            catch (Exception ex)
            {
                App.Logger.Error($"Failed to scan page {pageTag}: {ex.Message}");
            }
        }

        private void ScrollToSearchItem(SearchBarItem item)
        {
            try
            {
                var pageControl = this.FindControl<TransitioningContentControl>("PageContentControl");
                if (pageControl?.Content is not Control pageView) return;

                if (!string.IsNullOrWhiteSpace(item.ParentSectionName))
                {
                    var parentExpander = pageView.GetVisualDescendants()
                        .OfType<CardExpander>()
                        .FirstOrDefault(ce => (ce.Header as string) == item.ParentSectionName);

                    parentExpander?.IsExpanded = true;
                }

                Control? targetControl = null;

                switch (item.Category)
                {
                    case "Section":
                        targetControl = pageView.GetVisualDescendants()
                            .OfType<CardExpander>()
                            .FirstOrDefault(ce => (ce.Header as string) == item.DisplayName);
                        break;

                    case "Setting":
                        targetControl = pageView.GetVisualDescendants()
                            .OfType<OptionControl>()
                            .FirstOrDefault(oc => oc.Header == item.DisplayName);
                        break;

                    case "Action":
                        targetControl = pageView.GetVisualDescendants()
                            .OfType<CardAction>()
                            .FirstOrDefault(ca => (ca.Content as string) == item.DisplayName);
                        break;

                    case "Label":
                        targetControl = pageView.GetVisualDescendants()
                            .OfType<TextBlock>()
                            .FirstOrDefault(tb => tb.Text == item.DisplayName);
                        break;
                }

                targetControl?.BringIntoView();
            }
            catch (Exception ex)
            {
                App.Logger.Error($"Failed scrolling to item: {ex.Message}");
            }
        }

        private void SaveCurrentPage()
        {
            if (_viewModel?.CurrentPage != null)
            {
                App.State.Prop.LastPage = _viewModel.CurrentPage.GetType().FullName;
                App.State.SaveSetting("LastPage");
            }
        }
        #region Event Handlers

        private async void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            if (MainWindowViewModel.HasUnsavedChanges)
            {
                e.Cancel = true;

                var result = await Frontend.ShowMessageBox(
                    Strings.Menu_UnsavedChangesPrompt,
                    MessageBoxImage.Warning,
                    MessageBoxButton.YesNoCancel
                );

                if (result == MessageBoxResult.Yes)
                    _viewModel?.SaveSettings();
                else if (result == MessageBoxResult.Cancel)
                    return;

                this.Closing -= MainWindow_Closing;
                this.Close();
                return;
            }

            State.Width = this.Width;
            State.Height = this.Height;
            State.Left = this.Position.X;
            State.Top = this.Position.Y;

            SaveCurrentPage();
        }

        private void MainWindow_Closed(object? sender, EventArgs e)
        {
            _halloweenTimer?.Stop();
            _halloweenParticles.Clear();
            NotificationManager = null;

            App.Logger.Info("Settings window closed");
        }

        private void StartHalloweenOverlay()
        {
            _halloweenLastTick = DateTime.UtcNow;
            _halloweenLastSpawn = DateTime.MinValue;
            _halloweenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            _halloweenTimer.Tick += HalloweenTimer_Tick;
            _halloweenTimer.Start();
        }

        private void HalloweenTimer_Tick(object? sender, EventArgs e)
        {
            var overlay = this.FindControl<Canvas>("HalloweenOverlay");
            if (overlay is null)
                return;

            bool snow = App.Settings.Prop.Theme.GetFinal() == Enums.Theme.Christmas;
            bool enabled = snow || App.Settings.Prop.Theme.GetFinal() == Enums.Theme.Halloween;
            overlay.IsVisible = enabled;

            if (!enabled)
            {
                if (_halloweenParticles.Count > 0)
                {
                    overlay.Children.Clear();
                    _halloweenParticles.Clear();
                }

                _halloweenLastTick = DateTime.UtcNow;
                return;
            }

            DateTime now = DateTime.UtcNow;
            double delta = Math.Clamp((now - _halloweenLastTick).TotalSeconds, 0, 0.1);
            _halloweenLastTick = now;

            if (overlay.Bounds.Width > 0 && overlay.Bounds.Height > 0 &&
                _halloweenParticles.Count < 8 &&
                (now - _halloweenLastSpawn).TotalSeconds >= 1.35)
            {
                if (snow)
                    SpawnSnowflake(overlay);
                else
                    SpawnHalloweenParticle(overlay, initialPlacement: _halloweenParticles.Count < 4);
                _halloweenLastSpawn = now;
            }

            for (int i = _halloweenParticles.Count - 1; i >= 0; i--)
            {
                HalloweenParticle particle = _halloweenParticles[i];
                particle.Age += delta;
                particle.X += particle.Velocity * delta;

                Canvas.SetLeft(particle.Visual, particle.X);
                Canvas.SetTop(particle.Visual,
                    particle.BaseY + particle.FallSpeed * particle.Age + Math.Sin(particle.Age * particle.BobSpeed) * particle.BobAmount);
                particle.Rotation.Angle = particle.RotationBase + Math.Sin(particle.Age * 2.2) * 7;

                if (particle.Age >= particle.Lifetime)
                {
                    overlay.Children.Remove(particle.Visual);
                    _halloweenParticles.RemoveAt(i);
                }
            }
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage(
            "Security",
            "CA5394:Do not use insecure randomness",
            Justification = "Randomness is cosmetic and is not used for security.")]
        private void SpawnHalloweenParticle(Canvas overlay, bool initialPlacement)
        {
            bool isGhost = _halloweenRandom.NextDouble() < 0.32;
            Control visual = isGhost ? CreateGhostVector() : CreateBatVector();
            double size = isGhost
                ? 34 + _halloweenRandom.NextDouble() * 30
                : 30 + _halloweenRandom.NextDouble() * 46;

            visual.Width = size;
            visual.Height = isGhost ? size * 1.08 : size * 0.58;
            visual.Opacity = isGhost
                ? 0.13 + _halloweenRandom.NextDouble() * 0.12
                : 0.15 + _halloweenRandom.NextDouble() * 0.18;

            bool leftToRight = _halloweenRandom.Next(2) == 0;
            double lifetime = 10 + _halloweenRandom.NextDouble() * 9;
            double distance = overlay.Bounds.Width + size * 2 + 24;
            double startX = leftToRight ? -size - 12 : overlay.Bounds.Width + size + 12;
            double velocity = (leftToRight ? 1 : -1) * distance / lifetime;

            double initialProgress = 0;
            if (initialPlacement)
            {
                initialProgress = 0.14 + _halloweenRandom.NextDouble() * 0.66;
                startX += velocity * lifetime * initialProgress;
            }

            double maxY = Math.Max(90, overlay.Bounds.Height - visual.Height - 60);
            double y = 48 + _halloweenRandom.NextDouble() * Math.Max(1, maxY - 48);
            double rotationBase = _halloweenRandom.Next(-12, 13);
            var rotation = new RotateTransform(rotationBase);
            visual.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
            visual.RenderTransform = rotation;

            Canvas.SetLeft(visual, startX);
            Canvas.SetTop(visual, y);
            overlay.Children.Add(visual);
            _halloweenParticles.Add(new HalloweenParticle
            {
                Visual = visual,
                Rotation = rotation,
                X = startX,
                BaseY = y,
                Velocity = velocity,
                Age = initialProgress * lifetime,
                Lifetime = lifetime,
                BobAmount = 10 + _halloweenRandom.NextDouble() * 18,
                BobSpeed = 1.4 + _halloweenRandom.NextDouble() * 1.4,
                RotationBase = rotationBase
            });
        }

        private void SpawnSnowflake(Canvas overlay)
        {
            double size = _halloweenRandom.Next(10, 22);
            var rotation = new RotateTransform();
            var flake = new TextBlock
            {
                Text = "❄", FontSize = size, Foreground = Brushes.White, Opacity = 0.45,
                RenderTransform = rotation, IsHitTestVisible = false
            };
            overlay.Children.Add(flake);
            _halloweenParticles.Add(new HalloweenParticle
            {
                Visual = flake, Rotation = rotation, X = _halloweenRandom.NextDouble() * overlay.Bounds.Width,
                BaseY = -size, FallSpeed = 26, Velocity = 4, BobAmount = 2, BobSpeed = 1,
                Lifetime = (overlay.Bounds.Height + size) / 26
            });
        }

        private static Avalonia.Controls.Shapes.Path CreateBatVector()
        {
            return new Avalonia.Controls.Shapes.Path
            {
                Stretch = Stretch.Uniform,
                Fill = new SolidColorBrush(Color.Parse("#14081C")),
                Stroke = new SolidColorBrush(Color.Parse("#FF7A00")),
                StrokeThickness = 0.7,
                Data = Geometry.Parse("M2,18 C10,7 18,8 25,14 C27,7 30,4 32,11 C34,4 37,7 39,14 C46,8 54,7 62,18 C53,16 48,21 44,27 C39,23 35,22 32,27 C29,22 25,23 20,27 C16,21 11,16 2,18 Z")
            };
        }

        private static Grid CreateGhostVector()
        {
            var ghost = new Grid();
            ghost.Children.Add(new Avalonia.Controls.Shapes.Path
            {
                Stretch = Stretch.Fill,
                Fill = new SolidColorBrush(Color.Parse("#FFF1DA")),
                Stroke = new SolidColorBrush(Color.Parse("#FF9A3C")),
                StrokeThickness = 0.8,
                Data = Geometry.Parse("M8,38 V20 C8,9 15,2 24,2 C33,2 40,9 40,20 V38 L34,32 L29,38 L24,32 L19,38 L14,32 Z")
            });

            ghost.Children.Add(new Avalonia.Controls.Shapes.Ellipse
            {
                Width = 5,
                Height = 7,
                Margin = new Thickness(0, 0, 12, 5),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Fill = new SolidColorBrush(Color.Parse("#301838"))
            });
            ghost.Children.Add(new Avalonia.Controls.Shapes.Ellipse
            {
                Width = 5,
                Height = 7,
                Margin = new Thickness(12, 0, 0, 5),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Fill = new SolidColorBrush(Color.Parse("#301838"))
            });

            return ghost;
        }

        #endregion
    }
}
