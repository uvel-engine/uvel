using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
#if NET8_0_OR_GREATER || UVEL_WEBVIEW2
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Web.WebView2.Core;
#endif

namespace Uvel.WPF
{
    // ═══════════════════════════════════════════════════════════════════════════
    // 1. UVEL WEBVIEW HOST (Chromium WebView2 on .NET 8, WPF WebBrowser fallback)
    //    Enables instant native browsers like "DBrowser" & rich HTML/PDF views.
    // ═══════════════════════════════════════════════════════════════════════════

    public class UvelWebViewHost : Grid
    {
        private readonly WpfEngine _engine;
        private string _currentUrl = "";
        private string _htmlContent = "";
        private bool _usingWebView2;

#if NET8_0_OR_GREATER || UVEL_WEBVIEW2
        private WebView2 _webView2;
        private bool _webView2Ready;
        private string _pendingNavigation;
        private string _pendingHtml;
#endif
        private WebBrowser _fallbackBrowser;
        private Border _statusOverlay;
        private TextBlock _statusText;

        public string OnNavigateHandler { get; set; }
        public string OnLoadedHandler { get; set; }
        public string OnTitleChangedHandler { get; set; }

        public string OnNavigationCompletedHandler
        {
            get { return OnLoadedHandler; }
            set { OnLoadedHandler = value; }
        }

        public string OnSourceChangedHandler
        {
            get { return OnNavigateHandler; }
            set { OnNavigateHandler = value; }
        }

        public string SourceUrl
        {
            get { return _currentUrl; }
            set { Navigate(value); }
        }

        public string HtmlContent
        {
            get { return _htmlContent; }
            set { LoadHtml(value); }
        }

        public string DocumentTitle { get; private set; }

        public UvelWebViewHost(WpfEngine engine) : this(engine, null)
        {
        }

        public UvelWebViewHost(WpfEngine engine, string controlName)
        {
            _engine = engine;
            if (!string.IsNullOrEmpty(controlName)) Name = controlName;
            Background = new SolidColorBrush(Color.FromRgb(15, 17, 26));
            ClipToBounds = true;
            InitializeControl();
        }

        private void InitializeControl()
        {
            _statusOverlay = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(200, 15, 23, 42)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 8, 14, 8),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(12),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            _statusText = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontSize = 12,
                Text = "Loading..."
            };
            _statusOverlay.Child = _statusText;

#if NET8_0_OR_GREATER || UVEL_WEBVIEW2
            try
            {
                _webView2 = new WebView2
                {
                    DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 15, 17, 26)
                };
                Children.Add(_webView2);
                Children.Add(_statusOverlay);
                _usingWebView2 = true;

                Loaded += async delegate
                {
                    if (_webView2Ready) return;
                    try
                    {
                        string userDataFolder = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "Uvel", "WebView2Cache");
                        Directory.CreateDirectory(userDataFolder);
                        CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
                        await _webView2.EnsureCoreWebView2Async(env);
                        _webView2Ready = true;

                        _webView2.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = true;
                        _webView2.CoreWebView2.Settings.IsStatusBarEnabled = false;
                        _webView2.CoreWebView2.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs args)
                        {
                            // Keep links inside the personal browser window instead of spawning Edge popups
                            args.Handled = true;
                            Navigate(args.Uri);
                        };
                        _webView2.CoreWebView2.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs args)
                        {
                            _currentUrl = args.Uri ?? "";
                            ShowLoadingStatus("Loading " + _currentUrl);
                            PublishBrowserState();
                            if (!string.IsNullOrEmpty(OnNavigateHandler))
                                _engine.ExecuteHandler(OnNavigateHandler, this);
                        };
                        _webView2.CoreWebView2.NavigationCompleted += delegate(object s, CoreWebView2NavigationCompletedEventArgs args)
                        {
                            HideLoadingStatus();
                            if (_webView2.Source != null) _currentUrl = _webView2.Source.ToString();
                            DocumentTitle = _webView2.CoreWebView2.DocumentTitle ?? "";
                            PublishBrowserState();
                            if (!string.IsNullOrEmpty(OnLoadedHandler))
                                _engine.ExecuteHandler(OnLoadedHandler, this);
                        };
                        _webView2.CoreWebView2.DocumentTitleChanged += delegate
                        {
                            DocumentTitle = _webView2.CoreWebView2.DocumentTitle ?? "";
                            PublishBrowserState();
                            if (!string.IsNullOrEmpty(OnTitleChangedHandler))
                                _engine.ExecuteHandler(OnTitleChangedHandler, this);
                        };

                        if (!string.IsNullOrEmpty(_pendingHtml))
                        {
                            string html = _pendingHtml;
                            _pendingHtml = null;
                            _webView2.NavigateToString(html);
                        }
                        else if (!string.IsNullOrEmpty(_pendingNavigation))
                        {
                            string target = _pendingNavigation;
                            _pendingNavigation = null;
                            Navigate(target);
                        }
                    }
                    catch (Exception ex)
                    {
                        _engine.Log("WARN", "WebView2 runtime unavailable, switching to WPF WebBrowser fallback: " + ex.Message);
                        SwitchToFallbackBrowser();
                    }
                };
                return;
            }
            catch (Exception ex)
            {
                _engine.Log("WARN", "WebView2 init skipped, using fallback browser: " + ex.Message);
            }
#endif
            SwitchToFallbackBrowser();
        }

        private void SwitchToFallbackBrowser()
        {
            _usingWebView2 = false;
            Children.Clear();
            _fallbackBrowser = new WebBrowser();
            SilenceWebBrowserScriptErrors(_fallbackBrowser);
            _fallbackBrowser.Navigating += delegate(object s, System.Windows.Navigation.NavigatingCancelEventArgs args)
            {
                if (args.Uri != null)
                {
                    _currentUrl = args.Uri.ToString();
                    ShowLoadingStatus("Loading " + _currentUrl);
                    PublishBrowserState();
                    if (!string.IsNullOrEmpty(OnNavigateHandler))
                        _engine.ExecuteHandler(OnNavigateHandler, this);
                }
            };
            _fallbackBrowser.LoadCompleted += delegate(object s, System.Windows.Navigation.NavigationEventArgs args)
            {
                HideLoadingStatus();
                if (args.Uri != null) _currentUrl = args.Uri.ToString();
                PublishBrowserState();
                if (!string.IsNullOrEmpty(OnLoadedHandler))
                    _engine.ExecuteHandler(OnLoadedHandler, this);
            };
            Children.Add(_fallbackBrowser);
            Children.Add(_statusOverlay);

            if (!string.IsNullOrEmpty(_htmlContent))
                _fallbackBrowser.NavigateToString(_htmlContent);
            else if (!string.IsNullOrEmpty(_currentUrl))
                Navigate(_currentUrl);
        }

        private static void SilenceWebBrowserScriptErrors(WebBrowser browser)
        {
            try
            {
                browser.Navigated += delegate
                {
                    try
                    {
                        System.Reflection.FieldInfo fi = typeof(WebBrowser).GetField("_axIWebBrowser2",
                            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                        if (fi != null)
                        {
                            object comObj = fi.GetValue(browser);
                            if (comObj != null)
                            {
                                comObj.GetType().InvokeMember("Silent",
                                    System.Reflection.BindingFlags.SetProperty, null, comObj, new object[] { true });
                            }
                        }
                    }
                    catch { }
                };
            }
            catch { }
        }

        public void Navigate(string rawUrl)
        {
            if (string.IsNullOrWhiteSpace(rawUrl)) return;
            string url = NormalizeUrl(rawUrl.Trim());
            _currentUrl = url;
            PublishBrowserState();

#if NET8_0_OR_GREATER || UVEL_WEBVIEW2
            if (_usingWebView2 && _webView2 != null)
            {
                if (!_webView2Ready)
                {
                    _pendingNavigation = url;
                    return;
                }
                try
                {
                    _webView2.CoreWebView2.Navigate(url);
                }
                catch (Exception ex)
                {
                    _engine.Log("WARN", "Navigate error: " + ex.Message);
                }
                return;
            }
#endif
            if (_fallbackBrowser != null)
            {
                try { _fallbackBrowser.Navigate(url); }
                catch (Exception ex) { _engine.Log("WARN", "Fallback Navigate error: " + ex.Message); }
            }
        }

        public void LoadHtml(string html)
        {
            _htmlContent = html ?? "";
#if NET8_0_OR_GREATER || UVEL_WEBVIEW2
            if (_usingWebView2 && _webView2 != null)
            {
                if (!_webView2Ready)
                {
                    _pendingHtml = _htmlContent;
                    return;
                }
                try { _webView2.NavigateToString(_htmlContent); } catch { }
                return;
            }
#endif
            if (_fallbackBrowser != null)
            {
                try { _fallbackBrowser.NavigateToString(_htmlContent); } catch { }
            }
        }

        public void GoBack()
        {
#if NET8_0_OR_GREATER || UVEL_WEBVIEW2
            if (_usingWebView2 && _webView2Ready && _webView2.CanGoBack) { _webView2.GoBack(); return; }
#endif
            if (_fallbackBrowser != null && _fallbackBrowser.CanGoBack) _fallbackBrowser.GoBack();
        }

        public void GoForward()
        {
#if NET8_0_OR_GREATER || UVEL_WEBVIEW2
            if (_usingWebView2 && _webView2Ready && _webView2.CanGoForward) { _webView2.GoForward(); return; }
#endif
            if (_fallbackBrowser != null && _fallbackBrowser.CanGoForward) _fallbackBrowser.GoForward();
        }

        public void ReloadPage()
        {
#if NET8_0_OR_GREATER || UVEL_WEBVIEW2
            if (_usingWebView2 && _webView2Ready) { _webView2.Reload(); return; }
#endif
            if (_fallbackBrowser != null) { try { _fallbackBrowser.Refresh(); } catch { } }
        }

        public void Reload()
        {
            ReloadPage();
        }

        public void ExecuteScript(string script)
        {
            if (string.IsNullOrWhiteSpace(script)) return;
#if NET8_0_OR_GREATER || UVEL_WEBVIEW2
            if (_usingWebView2 && _webView2Ready && _webView2 != null && _webView2.CoreWebView2 != null)
            {
                try { _ = _webView2.CoreWebView2.ExecuteScriptAsync(script); } catch { }
                return;
            }
#endif
            if (_fallbackBrowser != null)
            {
                try { _fallbackBrowser.InvokeScript("eval", new object[] { script }); } catch { }
            }
        }

        public static string NormalizeUrl(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "about:blank";
            if (input.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                input.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                input.StartsWith("file://", StringComparison.OrdinalIgnoreCase) ||
                input.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
                input.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                return input;
            }

            string expanded = UvelSystemApi.ExpandPath(input);
            if (File.Exists(expanded))
            {
                return new Uri(Path.GetFullPath(expanded)).AbsoluteUri;
            }

            // Treat query with spaces or no dots as a search query
            if (input.Contains(" ") || !input.Contains("."))
            {
                return "https://www.bing.com/search?q=" + Uri.EscapeDataString(input);
            }

            return "https://" + input;
        }

        private void PublishBrowserState()
        {
            if (_engine == null) return;
            string prefix = !string.IsNullOrEmpty(Name) ? Name : "browser";
            _engine.SetVariable(prefix + ".url", _currentUrl ?? "");
            _engine.SetVariable(prefix + ".title", DocumentTitle ?? "");
            _engine.SetVariable(prefix + "_url", _currentUrl ?? "");
            _engine.SetVariable(prefix + "_title", DocumentTitle ?? "");
            _engine.SetVariable("_browserUrl", _currentUrl ?? "");
            _engine.SetVariable("_browserTitle", DocumentTitle ?? "");
        }

        private void ShowLoadingStatus(string msg)
        {
            _statusText.Text = msg;
            _statusOverlay.Visibility = Visibility.Visible;
        }

        private void HideLoadingStatus()
        {
            _statusOverlay.Visibility = Visibility.Collapsed;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 2. UVEL DATA TABLE VIEW (Sortable, Filterable, Auto-Column CSV/JSON Grid)
    //    Powers instant structured data & spreadsheet apps without C# glue.
    // ═══════════════════════════════════════════════════════════════════════════

    public class UvelDataTableView : Border
    {
        private readonly WpfEngine _engine;
        private readonly DataGrid _grid;
        private readonly TextBox _filterBox;
        private readonly TextBlock _summaryLabel;
        private readonly Border _toolbar;
        private DataTable _dataTable;
        private DataView _dataView;

        public string OnRowSelectHandler { get; set; }
        public string OnRowDoubleClickHandler { get; set; }

        public string OnRowSelectedHandler
        {
            get { return OnRowSelectHandler; }
            set { OnRowSelectHandler = value; }
        }

        public string OnRowActivatedHandler
        {
            get { return OnRowDoubleClickHandler; }
            set { OnRowDoubleClickHandler = value; }
        }

        public bool ShowToolbar
        {
            get { return _toolbar.Visibility == Visibility.Visible; }
            set { _toolbar.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }
        }

        public int RowCount
        {
            get { return _dataView != null ? _dataView.Count : 0; }
        }

        public int ColumnCount
        {
            get { return _dataTable != null ? _dataTable.Columns.Count : 0; }
        }

        public UvelDataTableView(WpfEngine engine) : this(engine, null, true)
        {
        }

        public UvelDataTableView(WpfEngine engine, string controlName, bool showSearch)
        {
            _engine = engine;
            if (!string.IsNullOrEmpty(controlName)) Name = controlName;
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(12);
            ClipToBounds = true;

            Grid layout = new Grid();
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Built-in search & stats bar
            _toolbar = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(17, 24, 39)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 8, 12, 8),
                Visibility = showSearch ? Visibility.Visible : Visibility.Collapsed
            };

            Grid barGrid = new Grid();
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border searchWrap = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 5, 10, 5)
            };
            _filterBox = new TextBox
            {
                Background = Brushes.Transparent,
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                BorderThickness = new Thickness(0),
                FontSize = 13,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _filterBox.TextChanged += delegate { ApplyFilter(_filterBox.Text); };
            searchWrap.Child = _filterBox;
            Grid.SetColumn(searchWrap, 0);
            barGrid.Children.Add(searchWrap);

            _summaryLabel = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Text = "0 rows"
            };
            Grid.SetColumn(_summaryLabel, 1);
            barGrid.Children.Add(_summaryLabel);

            _toolbar.Child = barGrid;
            Grid.SetRow(_toolbar, 0);
            layout.Children.Add(_toolbar);

            // Modern Dark DataGrid
            _grid = new DataGrid
            {
                AutoGenerateColumns = true,
                IsReadOnly = true,
                CanUserSortColumns = true,
                CanUserResizeColumns = true,
                CanUserReorderColumns = true,
                SelectionMode = DataGridSelectionMode.Single,
                SelectionUnit = DataGridSelectionUnit.FullRow,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                VerticalGridLinesBrush = Brushes.Transparent,
                Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                RowBackground = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(20, 29, 49)),
                Foreground = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                BorderThickness = new Thickness(0),
                RowHeight = 36,
                ColumnHeaderHeight = 38,
                FontSize = 13,
                EnableRowVirtualization = true,
                EnableColumnVirtualization = true
            };
            VirtualizingPanel.SetIsVirtualizing(_grid, true);
            VirtualizingPanel.SetVirtualizationMode(_grid, VirtualizationMode.Recycling);

            Style headerStyle = new Style(typeof(DataGridColumnHeader));
            headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(23, 33, 53))));
            headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, new SolidColorBrush(Color.FromRgb(148, 163, 184))));
            headerStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 0, 12, 0)));
            headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(30, 41, 59))));
            headerStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
            _grid.ColumnHeaderStyle = headerStyle;

            Style cellStyle = new Style(typeof(DataGridCell));
            cellStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
            cellStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            Trigger selTrigger = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
            selTrigger.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235))));
            selTrigger.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
            cellStyle.Triggers.Add(selTrigger);
            _grid.CellStyle = cellStyle;

            _grid.AutoGeneratingColumn += delegate(object s, DataGridAutoGeneratingColumnEventArgs e)
            {
                e.Column.Width = new DataGridLength(1, DataGridLengthUnitType.Auto);
                e.Column.MinWidth = 90;
                e.Column.MaxWidth = 420;
            };

            _grid.SelectionChanged += delegate
            {
                PublishSelectedRow();
                if (!string.IsNullOrEmpty(OnRowSelectHandler))
                    _engine.ExecuteHandler(OnRowSelectHandler, this);
            };

            _grid.MouseDoubleClick += delegate
            {
                PublishSelectedRow();
                if (!string.IsNullOrEmpty(OnRowDoubleClickHandler))
                    _engine.ExecuteHandler(OnRowDoubleClickHandler, this);
            };

            Grid.SetRow(_grid, 1);
            layout.Children.Add(_grid);
            Child = layout;
        }

        public void LoadFromFile(string filePath, int maxRows = 5000)
        {
            UvelSystemApi.UvelTableData parsed = UvelSystemApi.ParseTableFromFile(filePath, maxRows);
            BindTableData(parsed);
        }

        public void LoadFromRawData(string rawText, int maxRows = 5000)
        {
            UvelSystemApi.UvelTableData parsed = UvelSystemApi.ParseTableFromText(rawText, maxRows);
            BindTableData(parsed);
        }

        public void BindTableData(UvelSystemApi.UvelTableData table)
        {
            _dataTable = new DataTable();
            if (table != null)
            {
                foreach (string col in table.Columns)
                {
                    _dataTable.Columns.Add(col, typeof(string));
                }

                foreach (Dictionary<string, string> row in table.Rows)
                {
                    DataRow dr = _dataTable.NewRow();
                    foreach (string col in table.Columns)
                    {
                        dr[col] = row.ContainsKey(col) ? (row[col] ?? "") : "";
                    }
                    _dataTable.Rows.Add(dr);
                }
            }

            _dataView = _dataTable.DefaultView;
            _grid.ItemsSource = _dataView;
            UpdateSummary();
        }

        public void ApplyFilter(string query)
        {
            if (_dataView == null || _dataTable == null) return;
            if (string.IsNullOrWhiteSpace(query) || _dataTable.Columns.Count == 0)
            {
                _dataView.RowFilter = "";
                UpdateSummary();
                return;
            }

            string escaped = query.Trim().Replace("'", "''").Replace("[", "[[]").Replace("%", "[%]").Replace("*", "[*]");
            List<string> clauses = new List<string>();
            foreach (DataColumn col in _dataTable.Columns)
            {
                clauses.Add(string.Format("CONVERT([{0}], 'System.String') LIKE '%{1}%'", col.ColumnName.Replace("]", "\\]"), escaped));
            }

            try
            {
                _dataView.RowFilter = string.Join(" OR ", clauses.ToArray());
            }
            catch
            {
                _dataView.RowFilter = "";
            }
            UpdateSummary();
        }

        private void PublishSelectedRow()
        {
            if (_engine == null) return;
            DataRowView drv = _grid.SelectedItem as DataRowView;
            if (drv == null) return;

            string prefix = !string.IsNullOrEmpty(Name) ? Name : "table";
            StringBuilder json = new StringBuilder("{");
            for (int i = 0; i < drv.DataView.Table.Columns.Count; i++)
            {
                if (i > 0) json.Append(",");
                string col = drv.DataView.Table.Columns[i].ColumnName;
                string val = drv[i] != null ? drv[i].ToString() : "";
                _engine.SetVariable(prefix + "." + col, val);
                json.Append("\"").Append(UvelSystemApi.EscapeJson(col)).Append("\":\"")
                    .Append(UvelSystemApi.EscapeJson(val)).Append("\"");
            }
            json.Append("}");
            _engine.SetVariable(prefix + ".selectedJson", json.ToString());
            _engine.SetVariable(prefix + ".selectedIndex", _grid.SelectedIndex);
        }

        private void UpdateSummary()
        {
            int visible = _dataView != null ? _dataView.Count : 0;
            int total = _dataTable != null ? _dataTable.Rows.Count : 0;
            int cols = _dataTable != null ? _dataTable.Columns.Count : 0;
            _summaryLabel.Text = visible == total
                ? string.Format("{0} rows · {1} columns", total, cols)
                : string.Format("{0} of {1} rows · {2} columns", visible, total, cols);

            if (_engine != null && !string.IsNullOrEmpty(Name))
            {
                _engine.SetVariable(Name + ".rowCount", visible);
                _engine.SetVariable(Name + ".totalRows", total);
                _engine.SetVariable(Name + ".columnCount", cols);
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 3. UVEL VIRTUAL IMAGE GALLERY (500 - 10,000+ Photos, Instant Keyboard Triage)
    //    Async decoded thumbnails, Arrow-key navigation, Delete/Backspace to Trash.
    // ═══════════════════════════════════════════════════════════════════════════

    public class UvelGalleryItem : INotifyPropertyChanged
    {
        private ImageSource _thumbnail;
        private bool _isMarked;
        private bool _loadingStarted;

        public string FullPath { get; set; }
        public string FileName { get; set; }
        public string SizeHuman { get; set; }
        public long SizeBytes { get; set; }
        public DateTime Modified { get; set; }
        public int ThumbPixelWidth { get; set; }

        public bool IsMarked
        {
            get { return _isMarked; }
            set
            {
                if (_isMarked != value)
                {
                    _isMarked = value;
                    Raise("IsMarked");
                }
            }
        }

        public ImageSource Thumbnail
        {
            get
            {
                if (_thumbnail == null && !_loadingStarted)
                {
                    _loadingStarted = true;
                    LoadThumbnailAsync();
                }
                return _thumbnail;
            }
        }

        private void LoadThumbnailAsync()
        {
            string path = FullPath;
            int decodeWidth = ThumbPixelWidth > 0 ? ThumbPixelWidth : 220;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(path, UriKind.Absolute);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    bmp.DecodePixelWidth = decodeWidth;
                    bmp.EndInit();
                    bmp.Freeze();

                    Application app = Application.Current;
                    if (app != null)
                    {
                        app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                        {
                            _thumbnail = bmp;
                            Raise("Thumbnail");
                        }));
                    }
                }
                catch { }
            });
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string prop)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(prop));
        }
    }

    public class UvelImageGalleryView : Border
    {
        private readonly WpfEngine _engine;
        private readonly ListBox _listBox;
        private readonly Image _previewImage;
        private readonly TextBlock _previewMeta;
        private readonly Border _previewPane;
        private readonly ObservableCollection<UvelGalleryItem> _items;
        private int _deletedCount;
        private double _tileSize = 156;
        private string _currentFolder = "";

        public string OnSelectHandler { get; set; }
        public string OnDeleteHandler { get; set; }
        public string OnOpenHandler { get; set; }
        public bool UseRecycleBin { get; set; }
        public bool EnableKeyboardDelete { get; set; }

        public double TileSize
        {
            get { return _tileSize; }
            set
            {
                _tileSize = Math.Max(72, Math.Min(360, value));
                _listBox.ItemTemplate = BuildTileTemplate(_tileSize);
            }
        }

        public bool ShowSplitPreview
        {
            get { return _previewPane.Visibility == Visibility.Visible; }
            set { _previewPane.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }
        }

        public UvelImageGalleryView(WpfEngine engine) : this(engine, null, 156, true)
        {
        }

        public UvelImageGalleryView(WpfEngine engine, string controlName, int thumbWidth, bool showInspector)
        {
            _engine = engine;
            if (!string.IsNullOrEmpty(controlName)) Name = controlName;
            _tileSize = Math.Max(72, Math.Min(360, thumbWidth));
            _items = new ObservableCollection<UvelGalleryItem>();
            UseRecycleBin = true;
            EnableKeyboardDelete = true;

            Background = new SolidColorBrush(Color.FromRgb(11, 15, 25));
            BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(12);
            ClipToBounds = true;

            Grid splitGrid = new Grid();
            splitGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            splitGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });

            // Left: Virtualized Wrap-like ListBox
            _listBox = new ListBox
            {
                ItemsSource = _items,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                SelectionMode = SelectionMode.Extended,
                Padding = new Thickness(8)
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_listBox, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(_listBox, ScrollBarVisibility.Auto);
            ScrollViewer.SetCanContentScroll(_listBox, true);
            VirtualizingPanel.SetIsVirtualizing(_listBox, true);
            VirtualizingPanel.SetVirtualizationMode(_listBox, VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(_listBox, ScrollUnit.Pixel);

            // WrapPanel items panel
            FrameworkElementFactory wrapFactory = new FrameworkElementFactory(typeof(WrapPanel));
            wrapFactory.SetValue(WrapPanel.OrientationProperty, Orientation.Horizontal);
            wrapFactory.SetValue(WrapPanel.IsItemsHostProperty, true);
            _listBox.ItemsPanel = new ItemsPanelTemplate(wrapFactory);
            _listBox.ItemTemplate = BuildTileTemplate(_tileSize);

            Style itemContainerStyle = new Style(typeof(ListBoxItem));
            itemContainerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(4)));
            itemContainerStyle.Setters.Add(new Setter(Control.MarginProperty, new Thickness(3)));
            itemContainerStyle.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(20, 27, 45))));
            itemContainerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(35, 48, 72))));
            itemContainerStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(2)));
            Trigger selTrig = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            selTrig.Setters.Add(new Setter(Control.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(56, 189, 248))));
            selTrig.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(30, 58, 95))));
            itemContainerStyle.Triggers.Add(selTrig);
            _listBox.ItemContainerStyle = itemContainerStyle;

            _listBox.SelectionChanged += delegate
            {
                OnSelectionUpdated();
            };

            _listBox.PreviewKeyDown += OnGalleryKeyDown;

            Grid.SetColumn(_listBox, 0);
            splitGrid.Children.Add(_listBox);

            // Right: Instant High-Res Inspector Pane
            _previewPane = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                BorderThickness = new Thickness(1, 0, 0, 0),
                Padding = new Thickness(16),
                Visibility = showInspector ? Visibility.Visible : Visibility.Collapsed
            };

            Grid prevGrid = new Grid();
            prevGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            prevGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Border imgFrame = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(9, 13, 22)),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(6),
                ClipToBounds = true
            };
            _previewImage = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(_previewImage, BitmapScalingMode.HighQuality);
            imgFrame.Child = _previewImage;
            Grid.SetRow(imgFrame, 0);
            prevGrid.Children.Add(imgFrame);

            _previewMeta = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontSize = 12,
                Margin = new Thickness(0, 12, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                Text = "Select a photo (Arrow keys to browse · Del to trash · Space to mark)"
            };
            Grid.SetRow(_previewMeta, 1);
            prevGrid.Children.Add(_previewMeta);

            _previewPane.Child = prevGrid;
            Grid.SetColumn(_previewPane, 1);
            splitGrid.Children.Add(_previewPane);

            Child = splitGrid;
        }

        private DataTemplate BuildTileTemplate(double size)
        {
            DataTemplate dt = new DataTemplate(typeof(UvelGalleryItem));

            FrameworkElementFactory root = new FrameworkElementFactory(typeof(Grid));
            root.SetValue(FrameworkElement.WidthProperty, size);
            root.SetValue(FrameworkElement.HeightProperty, size + 28);

            FrameworkElementFactory row0 = new FrameworkElementFactory(typeof(RowDefinition));
            row0.SetValue(RowDefinition.HeightProperty, new GridLength(size));
            FrameworkElementFactory row1 = new FrameworkElementFactory(typeof(RowDefinition));
            row1.SetValue(RowDefinition.HeightProperty, new GridLength(28));
            root.AppendChild(row0);
            root.AppendChild(row1);

            FrameworkElementFactory img = new FrameworkElementFactory(typeof(Image));
            img.SetBinding(Image.SourceProperty, new Binding("Thumbnail"));
            img.SetValue(Image.StretchProperty, Stretch.UniformToFill);
            img.SetValue(Grid.RowProperty, 0);
            root.AppendChild(img);

            FrameworkElementFactory caption = new FrameworkElementFactory(typeof(TextBlock));
            caption.SetBinding(TextBlock.TextProperty, new Binding("FileName"));
            caption.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(226, 232, 240)));
            caption.SetValue(TextBlock.FontSizeProperty, 11.0);
            caption.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            caption.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            caption.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 2, 4, 0));
            caption.SetValue(Grid.RowProperty, 1);
            root.AppendChild(caption);

            dt.VisualTree = root;
            return dt;
        }

        public int LoadFolder(string folderPath, bool recursive = false, string sortBy = "modified", int maxItems = 10000)
        {
            _items.Clear();
            _deletedCount = 0;
            _currentFolder = UvelSystemApi.ExpandPath(folderPath, _engine != null ? _engine.CurrentXmlPath : null);

            List<UvelSystemApi.UvelFileRecord> files = UvelSystemApi.ScanDirectory(_currentFolder, "images", recursive, sortBy, maxItems > 0 ? maxItems : 10000);
            int decodePx = (int)Math.Max(180, _tileSize * 1.5);

            foreach (UvelSystemApi.UvelFileRecord f in files)
            {
                _items.Add(new UvelGalleryItem
                {
                    FullPath = f.FullPath,
                    FileName = f.Name,
                    SizeBytes = f.SizeBytes,
                    SizeHuman = f.SizeHuman,
                    Modified = f.Modified,
                    ThumbPixelWidth = decodePx
                });
            }

            if (_items.Count > 0)
            {
                _listBox.SelectedIndex = 0;
                _listBox.Focus();
            }
            else
            {
                _previewImage.Source = null;
                _previewMeta.Text = "No images found in: " + UvelSystemApi.ExpandPath(folderPath);
            }

            PublishGalleryStats();
            return _items.Count;
        }

        public int DeleteSelected()
        {
            if (_listBox.SelectedItems.Count == 0) return 0;

            List<UvelGalleryItem> toRemove = new List<UvelGalleryItem>();
            foreach (object obj in _listBox.SelectedItems)
            {
                UvelGalleryItem gi = obj as UvelGalleryItem;
                if (gi != null) toRemove.Add(gi);
            }

            int nextIdx = _listBox.SelectedIndex;
            int deletedNow = 0;

            foreach (UvelGalleryItem item in toRemove)
            {
                if (UvelSystemApi.DeleteFile(item.FullPath, UseRecycleBin))
                {
                    _items.Remove(item);
                    deletedNow++;
                    _deletedCount++;
                }
            }

            if (_items.Count > 0)
            {
                _listBox.SelectedIndex = Math.Min(nextIdx, _items.Count - 1);
            }
            else
            {
                _previewImage.Source = null;
                _previewMeta.Text = "All images processed!";
            }

            PublishGalleryStats();
            if (deletedNow > 0 && !string.IsNullOrEmpty(OnDeleteHandler))
                _engine.ExecuteHandler(OnDeleteHandler, this);

            return deletedNow;
        }

        public void SelectNext()
        {
            if (_items.Count == 0) return;
            int idx = Math.Min(_items.Count - 1, _listBox.SelectedIndex + 1);
            _listBox.SelectedIndex = idx;
            _listBox.ScrollIntoView(_listBox.SelectedItem);
        }

        public void SelectPrevious()
        {
            if (_items.Count == 0) return;
            int idx = Math.Max(0, _listBox.SelectedIndex - 1);
            _listBox.SelectedIndex = idx;
            _listBox.ScrollIntoView(_listBox.SelectedItem);
        }

        public void ToggleMarkSelected()
        {
            UvelGalleryItem cur = _listBox.SelectedItem as UvelGalleryItem;
            if (cur != null)
            {
                cur.IsMarked = !cur.IsMarked;
                PublishGalleryStats();
            }
        }

        public int DeleteAllMarked()
        {
            List<UvelGalleryItem> marked = new List<UvelGalleryItem>();
            foreach (UvelGalleryItem item in _items)
            {
                if (item.IsMarked) marked.Add(item);
            }
            if (marked.Count == 0) return DeleteSelected();

            int removed = 0;
            foreach (UvelGalleryItem item in marked)
            {
                if (UvelSystemApi.DeleteFile(item.FullPath, UseRecycleBin))
                {
                    _items.Remove(item);
                    removed++;
                    _deletedCount++;
                }
            }

            if (_items.Count > 0 && _listBox.SelectedIndex < 0)
                _listBox.SelectedIndex = 0;

            PublishGalleryStats();
            if (removed > 0 && !string.IsNullOrEmpty(OnDeleteHandler))
                _engine.ExecuteHandler(OnDeleteHandler, this);

            return removed;
        }

        private void OnGalleryKeyDown(object sender, KeyEventArgs e)
        {
            if (EnableKeyboardDelete && (e.Key == Key.Delete || e.Key == Key.Back || e.Key == Key.X))
            {
                DeleteSelected();
                e.Handled = true;
            }
            else if (e.Key == Key.Space)
            {
                ToggleMarkSelected();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                UvelGalleryItem cur = _listBox.SelectedItem as UvelGalleryItem;
                if (cur != null)
                {
                    if (!string.IsNullOrEmpty(OnOpenHandler))
                        _engine.ExecuteHandler(OnOpenHandler, this);
                    else
                        UvelSystemApi.OpenWithDefaultApp(cur.FullPath);
                }
                e.Handled = true;
            }
        }

        private void OnSelectionUpdated()
        {
            UvelGalleryItem item = _listBox.SelectedItem as UvelGalleryItem;
            if (item == null)
            {
                PublishGalleryStats();
                return;
            }

            try
            {
                if (File.Exists(item.FullPath))
                {
                    BitmapImage full = new BitmapImage();
                    full.BeginInit();
                    full.UriSource = new Uri(item.FullPath, UriKind.Absolute);
                    full.CacheOption = BitmapCacheOption.OnLoad;
                    full.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    full.EndInit();
                    full.Freeze();
                    _previewImage.Source = full;

                    _previewMeta.Text = string.Format("{0}\n{1} × {2} px · {3} · {4:yyyy-MM-dd HH:mm}",
                        item.FileName, full.PixelWidth, full.PixelHeight, item.SizeHuman, item.Modified);
                }
            }
            catch
            {
                _previewMeta.Text = item.FileName + " · " + item.SizeHuman;
            }

            PublishGalleryStats();
            if (!string.IsNullOrEmpty(OnSelectHandler))
                _engine.ExecuteHandler(OnSelectHandler, this);
        }

        private void PublishGalleryStats()
        {
            if (_engine == null) return;
            string prefix = !string.IsNullOrEmpty(Name) ? Name : "gallery";
            UvelGalleryItem cur = _listBox.SelectedItem as UvelGalleryItem;

            _engine.SetVariable(prefix + ".count", _items.Count);
            _engine.SetVariable(prefix + ".deletedCount", _deletedCount);
            _engine.SetVariable(prefix + ".selectedCount", _listBox.SelectedItems.Count);
            _engine.SetVariable(prefix + ".selectedIndex", _listBox.SelectedIndex + 1);
            _engine.SetVariable(prefix + ".selectedPath", cur != null ? cur.FullPath : "");
            _engine.SetVariable(prefix + ".selectedName", cur != null ? cur.FileName : "");
            _engine.SetVariable(prefix + ".selectedSize", cur != null ? cur.SizeHuman : "");
            _engine.SetVariable(prefix + "_folder", _currentFolder ?? "");
            _engine.SetVariable(prefix + "_count", _items.Count);
            _engine.SetVariable(prefix + "_deletedCount", _deletedCount);
            _engine.SetVariable(prefix + "_selectedPath", cur != null ? cur.FullPath : "");
            _engine.SetVariable(prefix + "_selectedName", cur != null ? cur.FileName : "");
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 4. UVEL SMART FILE PREVIEWER (Auto-adapts to CSV/JSON, Image, HTML/PDF, Code)
    //    Powers: "Downloads papkamdagi oxirgi yuklangan faylni chiroyli och"
    // ═══════════════════════════════════════════════════════════════════════════

    public class UvelFilePreviewHost : Border
    {
        private readonly WpfEngine _engine;
        private readonly Grid _body;
        private string _currentPath;

        public string OnLoadedHandler { get; set; }

        public UvelFilePreviewHost(WpfEngine engine) : this(engine, null)
        {
        }

        public UvelFilePreviewHost(WpfEngine engine, string controlName)
        {
            _engine = engine;
            if (!string.IsNullOrEmpty(controlName)) Name = controlName;
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42));
            BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(12);
            ClipToBounds = true;

            _body = new Grid();
            Child = _body;
        }

        public void LoadFile(string rawPath)
        {
            _body.Children.Clear();
            UvelSystemApi.UvelFileRecord info = UvelSystemApi.InspectFile(rawPath, _engine != null ? _engine.CurrentXmlPath : null);

            if (info == null)
            {
                ShowPlaceholder("No file selected or file does not exist.", rawPath ?? "");
                return;
            }

            _currentPath = info.FullPath;
            if (_engine != null)
            {
                string prefix = !string.IsNullOrEmpty(Name) ? Name : "preview";
                _engine.SetVariable(prefix + ".path", info.FullPath);
                _engine.SetVariable(prefix + ".name", info.Name);
                _engine.SetVariable(prefix + ".ext", info.Extension);
                _engine.SetVariable(prefix + ".kind", info.Kind);
                _engine.SetVariable(prefix + ".size", info.SizeHuman);
                _engine.SetVariable(prefix + ".modified", info.Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
                _engine.SetVariable(prefix + "_path", info.FullPath);
                _engine.SetVariable(prefix + "_name", info.Name);
                _engine.SetVariable(prefix + "_ext", info.Extension);
                _engine.SetVariable(prefix + "_kind", info.Kind);
                _engine.SetVariable(prefix + "_size", info.SizeHuman);
            }

            switch (info.Kind)
            {
                case "table":
                {
                    UvelDataTableView table = new UvelDataTableView(_engine) { BorderThickness = new Thickness(0) };
                    table.LoadFromFile(info.FullPath);
                    _body.Children.Add(table);
                    break;
                }
                case "json":
                {
                    string raw = UvelSystemApi.ReadTextPreview(info.FullPath, 2 * 1024 * 1024);
                    UvelSystemApi.UvelTableData tabular = UvelSystemApi.ParseJsonTable(raw, 5000);
                    if (tabular.Rows.Count > 0 && tabular.Columns.Count > 0)
                    {
                        TabControl tabs = CreateDarkTabs();
                        UvelDataTableView table = new UvelDataTableView(_engine) { BorderThickness = new Thickness(0) };
                        table.BindTableData(tabular);
                        tabs.Items.Add(new TabItem { Header = "  Table View  ", Content = table, Foreground = Brushes.White });
                        tabs.Items.Add(new TabItem { Header = "  Formatted JSON  ", Content = CreateCodeViewer(UvelSystemApi.PrettyPrintJson(raw)), Foreground = Brushes.White });
                        _body.Children.Add(tabs);
                    }
                    else
                    {
                        _body.Children.Add(CreateCodeViewer(UvelSystemApi.PrettyPrintJson(raw)));
                    }
                    break;
                }
                case "image":
                {
                    Grid imgContainer = new Grid { Background = new SolidColorBrush(Color.FromRgb(9, 13, 22)) };
                    try
                    {
                        BitmapImage bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.UriSource = new Uri(info.FullPath, UriKind.Absolute);
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();

                        Image img = new Image
                        {
                            Source = bmp,
                            Stretch = Stretch.Uniform,
                            Margin = new Thickness(16)
                        };
                        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                        imgContainer.Children.Add(img);
                    }
                    catch (Exception ex)
                    {
                        ShowPlaceholder("Unable to decode image", ex.Message);
                        return;
                    }
                    _body.Children.Add(imgContainer);
                    break;
                }
                case "web":
                {
                    UvelWebViewHost web = new UvelWebViewHost(_engine);
                    web.Navigate(info.FullPath);
                    _body.Children.Add(web);
                    break;
                }
                case "markdown":
                case "text":
                {
                    string text = UvelSystemApi.ReadTextPreview(info.FullPath, 1024 * 1024);
                    _body.Children.Add(CreateCodeViewer(text));
                    break;
                }
                default:
                {
                    ShowBinarySummary(info);
                    break;
                }
            }

            if (_engine != null && !string.IsNullOrEmpty(OnLoadedHandler))
            {
                _engine.ExecuteHandler(OnLoadedHandler, this);
            }
        }

        private TabControl CreateDarkTabs()
        {
            return new TabControl
            {
                Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0)
            };
        }

        private UIElement CreateCodeViewer(string text)
        {
            TextBox viewer = new TextBox
            {
                Text = text ?? "",
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = new SolidColorBrush(Color.FromRgb(11, 15, 25)),
                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"),
                FontSize = 13,
                Padding = new Thickness(16),
                BorderThickness = new Thickness(0)
            };
            return viewer;
        }

        private void ShowBinarySummary(UvelSystemApi.UvelFileRecord info)
        {
            StackPanel card = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 480
            };

            card.Children.Add(new TextBlock
            {
                Text = "📦",
                FontSize = 48,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 12)
            });
            card.Children.Add(new TextBlock
            {
                Text = info.Name,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            card.Children.Add(new TextBlock
            {
                Text = string.Format("{0} · {1} · Modified {2:yyyy-MM-dd HH:mm}", info.Extension.ToUpperInvariant(), info.SizeHuman, info.Modified),
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 8, 0, 20)
            });

            StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };

            Button openBtn = new Button
            {
                Content = "Open in Default App",
                Padding = new Thickness(16, 8, 16, 8),
                Margin = new Thickness(0, 0, 10, 0),
                Background = new SolidColorBrush(Color.FromRgb(37, 99, 235)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            string captured = info.FullPath;
            openBtn.Click += delegate { UvelSystemApi.OpenWithDefaultApp(captured); };

            Button revealBtn = new Button
            {
                Content = "Reveal in Explorer",
                Padding = new Thickness(16, 8, 16, 8),
                Background = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand
            };
            revealBtn.Click += delegate { UvelSystemApi.RevealInExplorer(captured); };

            actions.Children.Add(openBtn);
            actions.Children.Add(revealBtn);
            card.Children.Add(actions);

            _body.Children.Add(card);
        }

        private void ShowPlaceholder(string title, string subtitle)
        {
            StackPanel sp = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            sp.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            if (!string.IsNullOrEmpty(subtitle))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = subtitle,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 6, 0, 0)
                });
            }
            _body.Children.Add(sp);
        }
    }
}
