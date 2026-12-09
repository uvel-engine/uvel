using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml;
// WpfUI.cs fayl boshiga qo'shing:
using System.Windows.Input;
namespace Uvel.WPF
{
    public class WpfUI
    {
        private WpfEngine _engine;
        private Dictionary<string, StyleDefinition> _styles;
        private List<PendingOsHostMount> _pendingOsMounts;

        private class PendingOsHostMount
        {
            public string MountBorderName;
            public string ControlName;
            public string TagKind;
            public XmlNode SourceNode;
        }
        
        public WpfUI(WpfEngine engine)  
        {
            _engine = engine;
            _styles = new Dictionary<string, StyleDefinition>();
            _pendingOsMounts = new List<PendingOsHostMount>();
        }
        
        public void ParseStyles(XmlNode stylesNode)
{
    if (stylesNode == null) return;
    
    foreach (XmlNode child in stylesNode.ChildNodes)
    {
        if (child.NodeType != XmlNodeType.Element) continue;
        
        if (child.Name == "Style")
        {
            string name = GetAttribute(child, "Name", "");
            string targetType = GetAttribute(child, "TargetType", "");
            
            if (!string.IsNullOrEmpty(name))
            {
                StyleDefinition style = new StyleDefinition();
                style.Name = name;
                style.TargetType = targetType;
                style.Properties = new Dictionary<string, string>();
                
                foreach (XmlNode propNode in child.ChildNodes)
                {
                    if (propNode.Name == "Setter")
                    {
                        string prop = GetAttribute(propNode, "Property", "");
                        string val = GetAttribute(propNode, "Value", "");
                        if (!string.IsNullOrEmpty(prop))
                        {
                            style.Properties[prop] = val;
                        }
                    }
                }
                
                _styles[name] = style;
            }
        }
    }
}
        
        public Window CreateWindow(XmlNode rootNode, XmlNode uiNode)
{
    _pendingOsMounts.Clear();
    string xaml = ConvertToXaml(rootNode, uiNode);

    try { File.WriteAllText("debug_output.xaml", xaml, Encoding.UTF8); } catch { }

    Window window = null;
    try
    {
        using (StringReader stringReader = new StringReader(xaml))
        using (XmlReader xmlReader = XmlReader.Create(stringReader))
        {
            window = (Window)XamlReader.Load(xmlReader);
        }
    }
    catch (Exception ex)
    {
        window = CreateErrorWindow(ex, xaml);
    }

    // Register controls IMMEDIATELY after XAML load, not in Loaded event
    if (window != null && window.Content != null)
    {
        RegisterNamedControlsFromContent(window);
        HydratePendingOsControls();
    }

    return window;
}

private void HydratePendingOsControls()
{
    if (_pendingOsMounts == null || _pendingOsMounts.Count == 0) return;

    foreach (PendingOsHostMount mount in _pendingOsMounts)
    {
        FrameworkElement hostElement = _engine.GetControl(mount.MountBorderName);
        Border mountBorder = hostElement as Border;
        if (mountBorder == null) continue;

        XmlNode node = mount.SourceNode;
        string ctrlName = mount.ControlName;
        FrameworkElement osControl = null;

        switch (mount.TagKind)
        {
            case "WebView":
            {
                UvelWebViewHost web = new UvelWebViewHost(_engine, ctrlName);
                web.OnNavigationCompletedHandler = GetAttribute(node, "onNavigationCompleted", GetAttribute(node, "onLoaded", ""));
                web.OnSourceChangedHandler = GetAttribute(node, "onSourceChanged", GetAttribute(node, "onUrlChanged", ""));
                web.OnTitleChangedHandler = GetAttribute(node, "onTitleChanged", "");
                string initialUrl = ResolveValue(GetAttribute(node, "Url", GetAttribute(node, "Source", "")));
                string initialHtml = GetAttribute(node, "Html", "");
                mountBorder.Child = web;
                osControl = web;

                if (!string.IsNullOrWhiteSpace(initialHtml))
                    web.LoadHtml(initialHtml);
                else if (!string.IsNullOrWhiteSpace(initialUrl))
                    web.Navigate(initialUrl);
                break;
            }
            case "DataTable":
            {
                bool showSearch = !GetAttribute(node, "ShowSearch", GetAttribute(node, "Searchable", "true")).Equals("false", StringComparison.OrdinalIgnoreCase);
                UvelDataTableView table = new UvelDataTableView(_engine, ctrlName, showSearch);
                table.OnRowSelectedHandler = GetAttribute(node, "onRowSelect", GetAttribute(node, "onSelectionChanged", ""));
                table.OnRowActivatedHandler = GetAttribute(node, "onRowDoubleClick", GetAttribute(node, "onRowActivate", ""));

                int maxRows = 5000;
                int.TryParse(GetAttribute(node, "MaxRows", "5000"), out maxRows);

                string src = ResolveValue(GetAttribute(node, "Source", GetAttribute(node, "File", GetAttribute(node, "Path", ""))));
                mountBorder.Child = table;
                osControl = table;

                if (!string.IsNullOrWhiteSpace(src))
                    table.LoadFromFile(src, maxRows);
                break;
            }
            case "ImageGallery":
            {
                int thumbW = 160;
                int.TryParse(GetAttribute(node, "ThumbSize", GetAttribute(node, "ItemSize", "160")), out thumbW);
                bool showInspector = !GetAttribute(node, "ShowPreview", GetAttribute(node, "ShowInspector", "true")).Equals("false", StringComparison.OrdinalIgnoreCase);
                bool permanentDelete = GetAttribute(node, "PermanentDelete", "false").Equals("true", StringComparison.OrdinalIgnoreCase);

                UvelImageGalleryView gallery = new UvelImageGalleryView(_engine, ctrlName, thumbW, showInspector)
                {
                    UseRecycleBin = !permanentDelete,
                    OnSelectHandler = GetAttribute(node, "onSelect", GetAttribute(node, "onSelectionChanged", "")),
                    OnDeleteHandler = GetAttribute(node, "onDelete", GetAttribute(node, "onTrash", "")),
                    OnOpenHandler = GetAttribute(node, "onOpen", GetAttribute(node, "onDoubleClick", ""))
                };

                bool recursive = GetAttribute(node, "Recursive", "false").Equals("true", StringComparison.OrdinalIgnoreCase);
                string sort = GetAttribute(node, "Sort", "newest");
                int maxCount = 5000;
                int.TryParse(GetAttribute(node, "Limit", GetAttribute(node, "MaxItems", "5000")), out maxCount);
                string folder = ResolveValue(GetAttribute(node, "Folder", GetAttribute(node, "Source", GetAttribute(node, "Path", ""))));

                mountBorder.Child = gallery;
                osControl = gallery;

                if (!string.IsNullOrWhiteSpace(folder))
                    gallery.LoadFolder(folder, recursive, sort, maxCount);
                break;
            }
            case "FilePreview":
            {
                UvelFilePreviewHost preview = new UvelFilePreviewHost(_engine, ctrlName)
                {
                    OnLoadedHandler = GetAttribute(node, "onFileLoaded", GetAttribute(node, "onLoaded", ""))
                };
                string src = ResolveValue(GetAttribute(node, "Source", GetAttribute(node, "File", GetAttribute(node, "Path", ""))));
                string autoLatestFolder = ResolveValue(GetAttribute(node, "LatestFrom", GetAttribute(node, "AutoLatest", "")));

                mountBorder.Child = preview;
                osControl = preview;

                if (!string.IsNullOrWhiteSpace(autoLatestFolder))
                {
                    UvelSystemApi.UvelFileRecord latest = UvelSystemApi.GetLatestFile(autoLatestFolder, GetAttribute(node, "Extensions", ""), false, _engine.CurrentXmlPath);
                    if (latest != null)
                        preview.LoadFile(latest.FullPath);
                }
                else if (!string.IsNullOrWhiteSpace(src))
                {
                    preview.LoadFile(src);
                }
                break;
            }
            case "LiquidToggle":
            {
                bool initChecked = GetAttribute(node, "Checked", GetAttribute(node, "IsChecked", "false")).Equals("true", StringComparison.OrdinalIgnoreCase);
                string accent = ResolveValue(GetAttribute(node, "AccentColor", GetAttribute(node, "Accent", "#34C759")));
                string label = ResolveValue(GetAttribute(node, "Label", GetAttribute(node, "Text", "")));
                UvelLiquidToggle toggle = new UvelLiquidToggle(_engine, ctrlName, initChecked, accent, label)
                {
                    OnChangeHandler = GetAttribute(node, "onChange", GetAttribute(node, "onToggle", "")),
                    BoundVariable = GetAttribute(node, "Variable", GetAttribute(node, "Bind", ""))
                };
                mountBorder.Child = toggle;
                osControl = toggle;
                break;
            }
            case "LiquidSegmented":
            {
                string options = ResolveValue(GetAttribute(node, "Options", GetAttribute(node, "Items", "Overview,Spatial,System")));
                int selIdx = 0;
                int.TryParse(GetAttribute(node, "SelectedIndex", "0"), out selIdx);
                string accent = ResolveValue(GetAttribute(node, "AccentColor", GetAttribute(node, "Accent", "")));
                UvelLiquidSegmented seg = new UvelLiquidSegmented(_engine, ctrlName, options, selIdx, accent)
                {
                    OnChangeHandler = GetAttribute(node, "onChange", GetAttribute(node, "onSelect", GetAttribute(node, "onSelectionChanged", ""))),
                    BoundVariable = GetAttribute(node, "Variable", GetAttribute(node, "Bind", ""))
                };
                mountBorder.Child = seg;
                osControl = seg;
                break;
            }
            case "DynamicIsland":
            {
                string icon = ResolveValue(GetAttribute(node, "Icon", "✦"));
                string title = ResolveValue(GetAttribute(node, "Title", GetAttribute(node, "Text", "Uvel Liquid OS")));
                string detail = ResolveValue(GetAttribute(node, "Detail", GetAttribute(node, "Subtitle", "Spatial fluid engine active")));
                string accent = ResolveValue(GetAttribute(node, "AccentColor", GetAttribute(node, "Accent", "#38BDF8")));
                UvelDynamicIsland island = new UvelDynamicIsland(_engine, ctrlName, icon, title, detail, accent)
                {
                    OnClickHandler = GetAttribute(node, "onClick", "")
                };
                mountBorder.Child = island;
                osControl = island;
                break;
            }
            case "LiquidSlider":
            {
                double min = 0, max = 100, val = 72;
                double.TryParse(GetAttribute(node, "Min", "0"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out min);
                double.TryParse(GetAttribute(node, "Max", "100"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out max);
                double.TryParse(ResolveValue(GetAttribute(node, "Value", "72")), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out val);
                string icon = ResolveValue(GetAttribute(node, "Icon", "☀"));
                string label = ResolveValue(GetAttribute(node, "Label", GetAttribute(node, "Title", "")));
                string accent = ResolveValue(GetAttribute(node, "AccentColor", GetAttribute(node, "Accent", "#FFFFFF")));
                UvelLiquidSlider slider = new UvelLiquidSlider(_engine, ctrlName, min, max, val, icon, label, accent)
                {
                    OnChangeHandler = GetAttribute(node, "onChange", GetAttribute(node, "onValueChanged", "")),
                    BoundVariable = GetAttribute(node, "Variable", GetAttribute(node, "Bind", ""))
                };
                mountBorder.Child = slider;
                osControl = slider;
                break;
            }
            case "LiquidOrb":
            {
                string colorHex = ResolveValue(GetAttribute(node, "Color", GetAttribute(node, "AccentColor", "#38BDF8")));
                double size = 340, blur = 95, opacity = 0.45;
                double.TryParse(GetAttribute(node, "Size", "340"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out size);
                double.TryParse(GetAttribute(node, "Blur", "95"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out blur);
                double.TryParse(GetAttribute(node, "Opacity", "0.45"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out opacity);
                bool animate = !GetAttribute(node, "Animate", "true").Equals("false", StringComparison.OrdinalIgnoreCase);
                UvelLiquidOrb orb = new UvelLiquidOrb(colorHex, size, blur, opacity, animate);
                mountBorder.IsHitTestVisible = false;
                mountBorder.Child = orb;
                osControl = orb;
                break;
            }
            case "LiquidWindowBar":
            {
                string title = ResolveValue(GetAttribute(node, "Title", "Uvel Liquid"));
                string subtitle = ResolveValue(GetAttribute(node, "Subtitle", ""));
                bool lights = !GetAttribute(node, "TrafficLights", "true").Equals("false", StringComparison.OrdinalIgnoreCase);
                UvelLiquidWindowBar winBar = new UvelLiquidWindowBar(_engine, ctrlName, title, subtitle, lights);
                mountBorder.Child = winBar;
                osControl = winBar;
                break;
            }
        }

        if (osControl != null && !string.IsNullOrEmpty(ctrlName))
        {
            osControl.Name = ctrlName;
            _engine.RegisterControl(ctrlName, osControl);
        }
    }
}

private void RegisterNamedControlsFromContent(Window window)
{
    if (window.Content is FrameworkElement)
    {
        RegisterFromLogicalTree((FrameworkElement)window.Content);
    }
}

private void RegisterFromLogicalTree(FrameworkElement element)
{
    if (element == null) return;

    if (!string.IsNullOrEmpty(element.Name))
    {
        _engine.RegisterControl(element.Name, element);
    }

    if (element is Panel)
    {
        Panel panel = (Panel)element;
        foreach (UIElement child in panel.Children)
        {
            if (child is FrameworkElement)
            {
                RegisterFromLogicalTree((FrameworkElement)child);
            }
        }
    }
    else if (element is ContentControl)
    {
        ContentControl cc = (ContentControl)element;
        if (cc.Content is FrameworkElement)
        {
            RegisterFromLogicalTree((FrameworkElement)cc.Content);
        }
    }
    else if (element is Decorator)
    {
        Decorator dec = (Decorator)element;
        if (dec.Child is FrameworkElement)
        {
            RegisterFromLogicalTree((FrameworkElement)dec.Child);
        }
    }
    else if (element is ItemsControl)
    {
        ItemsControl ic = (ItemsControl)element;
        for (int i = 0; i < ic.Items.Count; i++)
        {
            if (ic.Items[i] is FrameworkElement)
            {
                RegisterFromLogicalTree((FrameworkElement)ic.Items[i]);
            }
        }
    }
    else if (element is ScrollViewer)
    {
        ScrollViewer sv = (ScrollViewer)element;
        if (sv.Content is FrameworkElement)
        {
            RegisterFromLogicalTree((FrameworkElement)sv.Content);
        }
    }
}
        
        private Window CreateErrorWindow(Exception ex, string xaml)
        {
            Window window = new Window();
            window.Title = "XAML Error";
            window.Width = 700;
            window.Height = 500;
            window.Background = new SolidColorBrush(Color.FromRgb(30, 30, 30));
            
            ScrollViewer scroll = new ScrollViewer();
            StackPanel panel = new StackPanel();
            panel.Margin = new Thickness(20);
            
            TextBlock errorTitle = new TextBlock();
            errorTitle.Text = "XAML Parse Error:";
            errorTitle.Foreground = Brushes.Red;
            errorTitle.FontSize = 18;
            errorTitle.FontWeight = FontWeights.Bold;
            panel.Children.Add(errorTitle);
            
            TextBox errorText = new TextBox();
            errorText.Text = ex.Message + "\n\n" + ex.StackTrace;
            errorText.Foreground = Brushes.White;
            errorText.Background = new SolidColorBrush(Color.FromRgb(45, 45, 45));
            errorText.IsReadOnly = true;
            errorText.TextWrapping = TextWrapping.Wrap;
            errorText.AcceptsReturn = true;
            errorText.Height = 150;
            errorText.Margin = new Thickness(0, 10, 0, 10);
            panel.Children.Add(errorText);
            
            TextBlock xamlTitle = new TextBlock();
            xamlTitle.Text = "Generated XAML:";
            xamlTitle.Foreground = Brushes.Yellow;
            xamlTitle.FontSize = 14;
            panel.Children.Add(xamlTitle);
            
            TextBox xamlText = new TextBox();
            xamlText.Text = xaml;
            xamlText.Foreground = Brushes.LightGreen;
            xamlText.Background = new SolidColorBrush(Color.FromRgb(25, 25, 25));
            xamlText.FontFamily = new FontFamily("Consolas");
            xamlText.IsReadOnly = true;
            xamlText.TextWrapping = TextWrapping.Wrap;
            xamlText.AcceptsReturn = true;
            xamlText.Height = 250;
            panel.Children.Add(xamlText);
            
            scroll.Content = panel;
            window.Content = scroll;
            
            return window;
        }
        
        private string ConvertToXaml(XmlNode rootNode, XmlNode uiNode)
        {
            StringBuilder xaml = new StringBuilder();
            
            string title = GetAttribute(rootNode, "Title", GetAttribute(rootNode, "Name", "Uvel App"));
            string width = GetAttribute(rootNode, "Width", "800");
            string height = GetAttribute(rootNode, "Height", "600");
            string theme = GetAttribute(rootNode, "Theme", "Dark").ToLower();
            string explicitBg = ResolveValue(GetAttribute(rootNode, "Background", ""));
            string chromeless = GetAttribute(rootNode, "Chromeless", GetAttribute(rootNode, "WindowStyle", "")).ToLowerInvariant();
            string windowRadius = GetAttribute(rootNode, "WindowCornerRadius", GetAttribute(rootNode, "CornerRadius", ""));
            bool isChromeless = chromeless == "true" || chromeless == "none" || chromeless == "apple" || chromeless == "liquid";

            string bgColor = !string.IsNullOrEmpty(explicitBg)
                ? ConvertToSolidColor(explicitBg)
                : (theme == "dark" ? "#090D18" : "#F5F5F7");
            string fgColor = theme == "dark" ? "#FFFFFF" : "#000000";
            
            xaml.AppendLine("<Window");
            xaml.AppendLine("    xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"");
            xaml.AppendLine("    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"");
            xaml.AppendLine("    Title=\"" + EscapeXml(title) + "\"");
            xaml.AppendLine("    Width=\"" + width + "\"");
            xaml.AppendLine("    Height=\"" + height + "\"");
            xaml.AppendLine("    UseLayoutRounding=\"True\"");
            xaml.AppendLine("    SnapsToDevicePixels=\"True\"");
            xaml.AppendLine("    TextOptions.TextFormattingMode=\"Ideal\"");
            xaml.AppendLine("    TextOptions.TextRenderingMode=\"ClearType\"");
            if (isChromeless)
            {
                xaml.AppendLine("    WindowStyle=\"None\"");
                xaml.AppendLine("    AllowsTransparency=\"True\"");
                xaml.AppendLine("    Background=\"Transparent\"");
            }
            else
            {
                xaml.AppendLine("    Background=\"" + bgColor + "\"");
            }
            xaml.AppendLine("    Foreground=\"" + fgColor + "\"");
            xaml.AppendLine("    WindowStartupLocation=\"CenterScreen\">");

            if (isChromeless)
            {
                string rad = string.IsNullOrEmpty(windowRadius) ? "26" : windowRadius;
                xaml.AppendLine("  <Border Margin=\"14\" CornerRadius=\"" + EscapeXml(rad) + "\" Background=\"" + bgColor + "\" BorderBrush=\"#40FFFFFF\" BorderThickness=\"1\" ClipToBounds=\"True\">");
                xaml.AppendLine("    <Border.Effect><DropShadowEffect Color=\"#000000\" BlurRadius=\"32\" ShadowDepth=\"10\" Opacity=\"0.55\"/></Border.Effect>");
            }
            
            // Convert UI content
            foreach (XmlNode child in uiNode.ChildNodes)
            {
                if (child.NodeType == XmlNodeType.Element)
                {
                    ConvertElement(child, xaml, isChromeless ? 2 : 1);
                    break; // Only first root element
                }
            }

            if (isChromeless)
            {
                xaml.AppendLine("  </Border>");
            }
            
            xaml.AppendLine("</Window>");
            
            return xaml.ToString();
        }
        



private int _autoNameIndex = 0;

// ConvertElement metodining boshida (attributes ishlanishidan OLDIN):

private void ConvertElement(XmlNode node, StringBuilder xaml, int indent)
{
    if (node == null || node.NodeType != XmlNodeType.Element) return;
    if (node.Name.StartsWith("#")) return;

    string indentStr = new string(' ', indent * 4);
    string originalName = NormalizeUvelElementName(node.Name, node);

    // Generative OS native controls (<WebView>, <Browser>, <DataTable>, <ImageGallery>, <FilePreview>)
    string osTagKind = ClassifyOsHostTag(originalName);
    if (osTagKind != null)
    {
        EmitOsHostPlaceholder(node, osTagKind, xaml, indentStr);
        return;
    }

    // Custom component check
    if (IsCustomComponent(originalName))
    {
        ConvertCustomComponent(node, xaml, indent);
        return;
    }

    string elementName = ConvertElementName(originalName);

    // Skip logic elements
    if (elementName == "Logic" || elementName == "Handler" || elementName == "Styles" ||
        elementName == "Style" || elementName == "Var" || elementName == "Variable" ||
        elementName == "Shortcuts" || elementName == "KeyBinding" ||
        elementName == "Bindings" || elementName == "Bind" || elementName == "Timer" ||
        elementName == "Include" || elementName == "ManualC" || elementName == "CSharp" ||
        elementName == "Code" || elementName == "Plugin" || elementName == "UsePlugin" ||
        elementName == "Components" || elementName == "Colors" || elementName == "Resources" ||
        elementName == "Import" || elementName == "Imports" || elementName == "UvelLibrary")
        return;

    // Grid definitions
    if (elementName == "Grid.RowDefinitions" || elementName == "Grid.ColumnDefinitions")
    {
        ConvertGridDefinitions(node, xaml, indentStr, elementName);
        return;
    }

    // Property elements
    if (node.Name.Contains(".") && !node.Name.StartsWith("Grid."))
    {
        ConvertPropertyElement(node, xaml, indent);
        return;
    }

    // Button/TextBox
    if (elementName == "Button" || elementName == "CustomButton")
    {
        bool hasPropertyElements = false;
        foreach (XmlNode child in node.ChildNodes)
        {
            if (child.NodeType == XmlNodeType.Element && child.Name.Contains("."))
            {
                hasPropertyElements = true;
                break;
            }
        }
        if (hasPropertyElements)
        {
            ConvertNativeElement(node, xaml, indent);
            return;
        }
        ConvertCustomButton(node, xaml, indentStr);
        return;
    }

    if (elementName == "TextBox" || elementName == "PasswordBox")
    {
        ConvertCustomTextBox(node, xaml, indentStr, elementName);
        return;
    }

    // ══════════════════════════════════════════════════════════════
    // AUTO-NAME: Agar onClick bor lekin Name yo'q bo'lsa
    // ══════════════════════════════════════════════════════════════
    string existingName = GetAttribute(node, "Name", "");
    if (string.IsNullOrEmpty(existingName)) existingName = GetAttribute(node, "x:Name", "");

    bool hasAnyEvent = false;
    if (node.Attributes != null)
    {
        foreach (XmlAttribute a in node.Attributes)
        {
            string an = a.Name.ToLowerInvariant();
            if (an.StartsWith("on") || an == "click" || an == "mousedown" || an == "mouseup" || an == "placeholder")
            {
                hasAnyEvent = true;
                break;
            }
        }
    }

    bool needsAutoName = string.IsNullOrEmpty(existingName) && hasAnyEvent;
    string autoGeneratedName = "";
    if (needsAutoName)
    {
        autoGeneratedName = StableAutoName(node, elementName.ToLowerInvariant());
    }

    // ══════════════════════════════════════════════════════════════

    xaml.Append(indentStr + "<" + elementName);

    // Auto-generated name qo'shish
    if (needsAutoName)
    {
        xaml.Append(" Name=\"" + autoGeneratedName + "\"");
    }

    // Attributes
    bool hasForeground = false;

    if (node.Attributes != null)
    {
        foreach (XmlAttribute attr in node.Attributes)
        {
            string lowerName = attr.Name.ToLower();
            if (lowerName == "foreground" || lowerName == "color") hasForeground = true;

            string xamlAttr = ConvertAttributeToXaml(elementName, attr.Name, ResolveValue(attr.Value));
            if (!string.IsNullOrEmpty(xamlAttr)) xaml.Append(xamlAttr);
        }
    }

    // Default foreground for text elements
    if (elementName == "TextBlock" && !hasForeground)
    {
        xaml.Append(" Foreground=\"#FFFFFF\"");
    }
    if (elementName == "Label" && !hasForeground)
    {
        xaml.Append(" Foreground=\"#FFFFFF\"");
    }

    // Check children
    bool hasChildElements = false;
    bool hasContextMenu = false;

    foreach (XmlNode child in node.ChildNodes)
    {
        if (child.NodeType == XmlNodeType.Element && !child.Name.StartsWith("#") &&
            child.Name != "Shadow" && child.Name != "BlurEffect" &&
            child.Name != "Glow" && child.Name != "ContextMenu")
        {
            hasChildElements = true;
        }
        if (child.Name == "ContextMenu") hasContextMenu = true;
    }

    bool hasContentAttr = false;
    if (node.Attributes != null)
    {
        foreach (XmlAttribute attr in node.Attributes)
        {
            if (attr.Name.ToLower() == "content") { hasContentAttr = true; break; }
        }
    }

    if (hasChildElements || hasContextMenu)
    {
        xaml.AppendLine(">");

        if (hasContextMenu)
        {
            XmlNode cmNode = node.SelectSingleNode("ContextMenu");
            ConvertContextMenu(cmNode, xaml, indent + 1);
        }

        foreach (XmlNode child in node.ChildNodes)
        {
            if (child.NodeType == XmlNodeType.Element &&
                child.Name != "Shadow" && child.Name != "BlurEffect" &&
                child.Name != "Glow" && child.Name != "ContextMenu")
            {
                ConvertElement(child, xaml, indent + 1);
            }
        }
        xaml.AppendLine(indentStr + "</" + elementName + ">");
    }
    else if (!string.IsNullOrWhiteSpace(node.InnerText) && !node.Name.Contains(".") && !hasContentAttr)
    {
        xaml.AppendLine(">" + EscapeXml(node.InnerText.Trim()) + "</" + elementName + ">");
    }
    else
    {
        xaml.AppendLine(" />");
    }
}

// ═══════════════════════════════════════════════════════════
// CUSTOM COMPONENT CHECK
// ═══════════════════════════════════════════════════════════
// WpfUI.cs da IsCustomComponent metodini yangilang:

private string NormalizeUvelElementName(string name, XmlNode node)
{
    if (string.IsNullOrEmpty(name)) return name;
    string lower = name.ToLower();

    if (lower == "uvelinput") return "TextBox";
    if (lower == "uvelbutton") return "Button";
    if (lower == "uvelcard" || lower == "uvelglass" || lower == "uvelglasscard") return "GlassCard";
    if (lower == "uveltopbar") return "GlassCard";
    if (lower == "uvelbadge") return "Badge";
    if (lower == "uveldivider") return "Divider";
    if (lower == "uvelicon") return "TextBlock";

    if (HasGlobalUvelImport(node))
    {
        if (lower == "input") return "TextBox";
        if (lower == "card" || lower == "glass" || lower == "glasscard") return "GlassCard";
        if (lower == "topbar") return "GlassCard";
        if (lower == "badge") return "Badge";
        if (lower == "divider") return "Divider";
        if (lower == "icon") return "TextBlock";
    }

    return name;
}

private bool HasGlobalUvelImport(XmlNode node)
{
    try
    {
        XmlDocument doc = node.OwnerDocument;
        if (doc == null || doc.DocumentElement == null) return false;
        XmlNodeList imports = doc.DocumentElement.SelectNodes("Import|Imports/Import");
        foreach (XmlNode im in imports)
        {
            string pkg = GetAttribute(im, "Package", "").ToLower();
            string alias = GetAttribute(im, "As", "").ToLower();
            if ((pkg == "uvel" || pkg == "uvel.all") && alias == "global") return true;
        }
    }
    catch { }
    return false;
}

private string ClassifyOsHostTag(string name)
{
    if (string.IsNullOrEmpty(name)) return null;
    switch (name)
    {
        case "WebView":
        case "WebView2":
        case "Browser":
        case "WebBrowser":
            return "WebView";
        case "DataTable":
        case "CsvTable":
        case "JsonTable":
        case "TableView":
            return "DataTable";
        case "ImageGallery":
        case "PhotoGrid":
        case "ImageGrid":
        case "PhotoGallery":
            return "ImageGallery";
        case "FilePreview":
        case "SmartPreview":
        case "FileInspector":
            return "FilePreview";
        case "LiquidToggle":
        case "iOSToggle":
        case "Switch":
            return "LiquidToggle";
        case "LiquidSegmented":
        case "LiquidTabs":
        case "SegmentedControl":
            return "LiquidSegmented";
        case "DynamicIsland":
        case "LiveIsland":
            return "DynamicIsland";
        case "LiquidSlider":
        case "FluidSlider":
            return "LiquidSlider";
        case "LiquidOrb":
        case "AuroraOrb":
            return "LiquidOrb";
        case "LiquidWindowBar":
        case "AppleTitleBar":
        case "WindowBar":
            return "LiquidWindowBar";
        default:
            return null;
    }
}

private void EmitOsHostPlaceholder(XmlNode node, string tagKind, StringBuilder xaml, string indentStr)
{
    _autoNameIndex++;
    string ctrlName = GetAttribute(node, "Name", GetAttribute(node, "x:Name", ""));
    if (string.IsNullOrEmpty(ctrlName))
        ctrlName = "_uvel_" + tagKind.ToLowerInvariant() + "_" + _autoNameIndex;

    string mountBorderName = "_uvel_mount_" + _autoNameIndex;

    _pendingOsMounts.Add(new PendingOsHostMount
    {
        MountBorderName = mountBorderName,
        ControlName = ctrlName,
        TagKind = tagKind,
        SourceNode = node
    });

    xaml.Append(indentStr + "<Border Name=\"" + EscapeXml(mountBorderName) + "\"");

    bool hasBg = false;
    if (node.Attributes != null)
    {
        foreach (XmlAttribute attr in node.Attributes)
        {
            string ln = attr.Name.ToLowerInvariant();
            if (ln == "name" || ln == "x:name" || ln == "id" ||
                ln == "url" || ln == "source" || ln == "file" || ln == "path" || ln == "folder" ||
                ln == "html" || ln == "showsearch" || ln == "searchable" || ln == "maxrows" ||
                ln == "thumbsize" || ln == "itemsize" || ln == "showpreview" || ln == "showinspector" ||
                ln == "permanentdelete" || ln == "recursive" || ln == "sort" || ln == "limit" ||
                ln == "maxitems" || ln == "latestfrom" || ln == "autolatest" || ln == "extensions" ||
                ln == "checked" || ln == "ischecked" || ln == "accent" || ln == "accentcolor" ||
                ln == "label" || ln == "title" || ln == "subtitle" || ln == "detail" || ln == "icon" ||
                ln == "options" || ln == "items" || ln == "selectedindex" || ln == "variable" || ln == "bind" ||
                ln == "min" || ln == "max" || ln == "value" || ln == "size" || ln == "blur" || ln == "animate" ||
                ln == "trafficlights" || ln == "color" ||
                ln.StartsWith("on"))
            {
                continue;
            }
            if (ln == "background" || ln == "bgcolor") hasBg = true;

            string xamlAttr = ConvertAttributeToXaml("Border", attr.Name, ResolveValue(attr.Value));
            if (!string.IsNullOrEmpty(xamlAttr))
                xaml.Append(xamlAttr);
        }
    }

    if (!hasBg)
        xaml.Append(" Background=\"Transparent\"");

    xaml.AppendLine("/>");
}

private bool IsCustomComponent(string name)
{
    switch (name)
    {
        case "Card":
        case "UvelCard":
        case "UvelGlass":
        case "UvelGlassCard":
        case "TopBar":
        case "UvelTopBar":
        case "GlassCard":
        case "GlassButton":
        case "StatCard":
        case "ActionCard":
        case "Avatar":
        case "Badge":
        case "StatusIndicator":
        case "IconButton":
        case "NavItem":
        case "SearchBar":
        case "Divider":
        case "Win11Button":
        case "iOSLiquidCard":
        case "LiquidCard":
        case "LiquidPanel":
        case "SpatialCard":
        case "LiquidPill":
        case "LiquidButton":
        case "LiquidDock":
            return true;
        default:
            if (_engine.Components != null)
            {
                return _engine.Components.HasComponent(name);
            }
            return false;
    }
}

// ═══════════════════════════════════════════════════════════
// CUSTOM COMPONENT CONVERTER
// ═══════════════════════════════════════════════════════════
private string ResolveValue(string value)
{
    if (_engine.Components != null && !string.IsNullOrEmpty(value))
    {
        return _engine.Components.ResolveAllReferences(value);
    }
    return value;
}
private void ConvertCustomComponent(XmlNode node, StringBuilder xaml, int indent)
{
    string componentName = NormalizeUvelElementName(node.Name, node);
    string indentStr = new string(' ', indent * 4);

    // Collect parameters
    Dictionary<string, string> p = new Dictionary<string, string>();
    if (node.Attributes != null)
    {
        foreach (XmlAttribute attr in node.Attributes)
        {
            // MUHIM: Har bir atribut qiymatini resolve qilish kerak!
            // {Color.BgDark} -> #05050A ga aylantiriladi
            
            p[attr.Name] = ResolveValue(attr.Value);
        }
    }

    switch (componentName)
    {
        case "Card":
        case "UvelCard":
        case "UvelGlass":
        case "UvelGlassCard":
        case "TopBar":
        case "UvelTopBar":
        case "GlassCard":
        case "iOSLiquidCard":
        case "LiquidCard":
        case "LiquidPanel":
        case "SpatialCard":
            GenerateGlassCard(xaml, p, node, indent);
            break;
        case "LiquidDock":
            GenerateLiquidDock(xaml, p, node, indent);
            break;
        case "GlassButton":
        case "LiquidPill":
        case "LiquidButton":
            GenerateGlassButton(xaml, p, node, indent);
            break;
        case "StatCard":
            GenerateStatCard(xaml, p, indent);
            break;
        case "ActionCard":
            GenerateActionCard(xaml, p, indent);
            break;
        case "Avatar":
            GenerateAvatar(xaml, p, indent);
            break;
        case "Badge":
            GenerateBadge(xaml, p, indent);
            break;
        case "StatusIndicator":
            GenerateStatusIndicator(xaml, p, indent);
            break;
        case "IconButton":
            GenerateIconButton(xaml, p, indent);
            break;
        case "NavItem":
            GenerateNavItem(xaml, p, indent);
            break;
        case "SearchBar":
            GenerateSearchBar(xaml, p, indent);
            break;
        case "Divider":
            GenerateDivider(xaml, p, indent);
            break;
        case "Win11Button":
            GenerateWin11Button(xaml, p, indent);
            break;

        default:
            if (_engine.Components != null && _engine.Components.HasComponent(componentName))
            {
                string expandedXml = _engine.Components.InstantiateComponent(componentName, p);
                if (!string.IsNullOrWhiteSpace(expandedXml))
                {
                    try
                    {
                        XmlDocument fragDoc = new XmlDocument();
                        fragDoc.LoadXml("<Root>" + expandedXml + "</Root>");
                        foreach (XmlNode expandedChild in fragDoc.DocumentElement.ChildNodes)
                        {
                            if (expandedChild.NodeType == XmlNodeType.Element)
                            {
                                ConvertElement(expandedChild, xaml, indent);
                            }
                        }
                        break;
                    }
                    catch (Exception ex)
                    {
                        _engine.Log("WARN", "Component '" + componentName + "' expand error: " + ex.Message);
                    }
                }
            }

            // Unknown component - render as error box
            xaml.AppendLine(indentStr + "<Border Background=\"#FF000030\" Padding=\"10\" CornerRadius=\"8\" Margin=\"4\">");
            xaml.AppendLine(indentStr + "    <TextBlock Text=\"Unknown: " + componentName + "\" Foreground=\"#FF6666\" FontSize=\"12\"/>");
            xaml.AppendLine(indentStr + "</Border>");
            break;
    }
}

// ═══════════════════════════════════════════════════════════
// HELPER METHOD
// ═══════════════════════════════════════════════════════════


// ═══════════════════════════════════════════════════════════
// WINDOWS 11 COLOR PALETTE (Barcha komponentlar uchun)
// ═══════════════════════════════════════════════════════════

// Default rang konstantalari (class boshida qo'shing):
private static class Win11Colors
{
    // Background
    public const string BgSolid = "#202020";
    public const string BgSubtle = "#FFFFFF05";
    public const string BgSecondary = "#FFFFFF08";
    public const string BgTertiary = "#FFFFFF0A";
    public const string BgHover = "#FFFFFF0F";
    public const string BgPressed = "#FFFFFF06";
    
    // Accent
    public const string AccentDefault = "#60CDFF";      // Windows 11 blue
    public const string AccentLight = "#99EBFF";
    public const string AccentDark = "#0078D4";
    
    // Text
    public const string TextPrimary = "#FFFFFF";
    public const string TextSecondary = "#FFFFFFB3";    // 70% white
    public const string TextTertiary = "#FFFFFF8A";     // 54% white  
    public const string TextDisabled = "#FFFFFF5C";     // 36% white
    
    // Border
    public const string BorderDefault = "#FFFFFF14";
    public const string BorderSubtle = "#FFFFFF0F";
    public const string BorderStrong = "#FFFFFF1E";
    
    // Surface
    public const string SurfaceCard = "#FFFFFF05";
    public const string SurfaceCardHover = "#FFFFFF08";
    
    // Status
    public const string Success = "#6CCB5F";
    public const string Warning = "#FCE100";
    public const string Error = "#FF99A4";
    public const string Info = "#60CDFF";
}

private string BuildGridPlacementAttrs(Dictionary<string, string> p)
{
    StringBuilder sb = new StringBuilder();
    string gr = GetParam(p, "Grid.Row", "");
    string gc = GetParam(p, "Grid.Column", "");
    string grs = GetParam(p, "Grid.RowSpan", "");
    string gcs = GetParam(p, "Grid.ColumnSpan", "");
    string w = GetParam(p, "Width", "");
    string h = GetParam(p, "Height", "");
    string ha = GetParam(p, "HorizontalAlignment", "");
    string va = GetParam(p, "VerticalAlignment", "");

    if (!string.IsNullOrEmpty(gr)) sb.Append(" Grid.Row=\"" + EscapeXml(gr) + "\"");
    if (!string.IsNullOrEmpty(gc)) sb.Append(" Grid.Column=\"" + EscapeXml(gc) + "\"");
    if (!string.IsNullOrEmpty(grs)) sb.Append(" Grid.RowSpan=\"" + EscapeXml(grs) + "\"");
    if (!string.IsNullOrEmpty(gcs)) sb.Append(" Grid.ColumnSpan=\"" + EscapeXml(gcs) + "\"");
    if (!string.IsNullOrEmpty(w)) sb.Append(" Width=\"" + EscapeXml(w) + "\"");
    if (!string.IsNullOrEmpty(h)) sb.Append(" Height=\"" + EscapeXml(h) + "\"");
    if (!string.IsNullOrEmpty(ha)) sb.Append(" HorizontalAlignment=\"" + EscapeXml(ha) + "\"");
    if (!string.IsNullOrEmpty(va)) sb.Append(" VerticalAlignment=\"" + EscapeXml(va) + "\"");
    return sb.ToString();
}

// ═══════════════════════════════════════════════════════════
// STAT CARD - Apple iOS 27 Refractive Liquid Glass Metric Card
// ═══════════════════════════════════════════════════════════
private void GenerateStatCard(StringBuilder xaml, Dictionary<string, string> p, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string icon = GetParam(p, "Icon", "✦");
    string value = GetParam(p, "Value", "0");
    string label = GetParam(p, "Label", "Metric");
    string trend = GetParam(p, "Trend", GetParam(p, "Delta", ""));
    string accentColor = ConvertToSolidColor(GetParam(p, "AccentColor", "#38BDF8"));
    string name = GetParam(p, "Name", "");
    string margin = GetParam(p, "Margin", "0");

    string iconBg = GetAccentBackground(accentColor);

    xaml.AppendLine(ind + "<Border" + BuildGridPlacementAttrs(p) +
        (!string.IsNullOrEmpty(margin) && margin != "0" ? " Margin=\"" + EscapeXml(margin) + "\"" : "") +
        " CornerRadius=\"22\" Padding=\"18\" BorderThickness=\"1\">");
    xaml.AppendLine(ind + "    <Border.Background>");
    xaml.AppendLine(ind + "        <LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"1,1\">");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#26FFFFFF\" Offset=\"0.0\"/>");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#12FFFFFF\" Offset=\"0.55\"/>");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#0AFFFFFF\" Offset=\"1.0\"/>");
    xaml.AppendLine(ind + "        </LinearGradientBrush>");
    xaml.AppendLine(ind + "    </Border.Background>");
    xaml.AppendLine(ind + "    <Border.BorderBrush>");
    xaml.AppendLine(ind + "        <LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0.8,1\">");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#68FFFFFF\" Offset=\"0.0\"/>");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#18FFFFFF\" Offset=\"0.5\"/>");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#2494A3B8\" Offset=\"1.0\"/>");
    xaml.AppendLine(ind + "        </LinearGradientBrush>");
    xaml.AppendLine(ind + "    </Border.BorderBrush>");
    xaml.AppendLine(ind + "    <StackPanel>");
    xaml.AppendLine(ind + "        <Grid>");
    xaml.AppendLine(ind + "            <Border Width=\"36\" Height=\"36\" CornerRadius=\"12\" Background=\"" + iconBg + "\" BorderBrush=\"#40FFFFFF\" BorderThickness=\"1\" HorizontalAlignment=\"Left\">");
    xaml.AppendLine(ind + "                <TextBlock Text=\"" + EscapeXml(icon) + "\" FontSize=\"16\" Foreground=\"" + accentColor + "\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>");
    xaml.AppendLine(ind + "            </Border>");
    if (!string.IsNullOrEmpty(trend))
    {
        xaml.AppendLine(ind + "            <Border CornerRadius=\"10\" Background=\"#1E34C759\" BorderBrush=\"#4434C759\" BorderThickness=\"1\" Padding=\"8,3\" HorizontalAlignment=\"Right\" VerticalAlignment=\"Center\">");
        xaml.AppendLine(ind + "                <TextBlock Text=\"" + EscapeXml(trend) + "\" FontSize=\"11\" FontWeight=\"SemiBold\" Foreground=\"#6EE7B7\"/>");
        xaml.AppendLine(ind + "            </Border>");
    }
    xaml.AppendLine(ind + "        </Grid>");
    xaml.AppendLine(ind + "        <TextBlock" + (!string.IsNullOrEmpty(name) ? " Name=\"" + name + "\"" : "") +
                    " Text=\"" + EscapeXml(value) + "\" FontSize=\"26\" FontWeight=\"Bold\" Foreground=\"#FFFFFF\" Margin=\"0,14,0,3\"/>");
    xaml.AppendLine(ind + "        <TextBlock Text=\"" + EscapeXml(label) + "\" FontSize=\"12.5\" Foreground=\"#B8CBD5E1\"/>");
    xaml.AppendLine(ind + "    </StackPanel>");
    xaml.AppendLine(ind + "</Border>");
}
/// <summary>
/// Accent rang uchun yarim-shaffof liquid background yaratish
/// </summary>
private string GetAccentBackground(string accentColor)
{
    if (string.IsNullOrEmpty(accentColor)) return "#28FFFFFF";
    Color c = UvelLiquidUI.ParseColor(accentColor, Color.FromRgb(56, 189, 248));
    return string.Format("#38{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
}

// ═══════════════════════════════════════════════════════════
// ACTION CARD - Apple iOS 27 Refractive List Row Card
// ═══════════════════════════════════════════════════════════
private void GenerateActionCard(StringBuilder xaml, Dictionary<string, string> p, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string icon = GetParam(p, "Icon", "");
    string title = GetParam(p, "Title", "");
    string subtitle = GetParam(p, "Subtitle", "");
    string badge = GetParam(p, "Badge", GetParam(p, "Value", ""));
    string accentColor = ConvertToSolidColor(GetParam(p, "AccentColor", "#38BDF8"));
    string name = GetParam(p, "Name", "");
    string margin = GetParam(p, "Margin", "0,0,0,8");

    string iconBg = GetAccentBackground(accentColor);

    xaml.AppendLine(ind + "<Border" + (!string.IsNullOrEmpty(name) ? " Name=\"" + name + "\"" : "") +
                    BuildGridPlacementAttrs(p) +
                    " CornerRadius=\"18\" Padding=\"14,12\" Margin=\"" + EscapeXml(margin) + "\" BorderThickness=\"1\" Cursor=\"Hand\">");
    xaml.AppendLine(ind + "    <Border.Background>");
    xaml.AppendLine(ind + "        <LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"1,1\">");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#20FFFFFF\" Offset=\"0.0\"/>");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#0DFFFFFF\" Offset=\"1.0\"/>");
    xaml.AppendLine(ind + "        </LinearGradientBrush>");
    xaml.AppendLine(ind + "    </Border.Background>");
    xaml.AppendLine(ind + "    <Border.BorderBrush>");
    xaml.AppendLine(ind + "        <LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0.8,1\">");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#50FFFFFF\" Offset=\"0.0\"/>");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#16FFFFFF\" Offset=\"1.0\"/>");
    xaml.AppendLine(ind + "        </LinearGradientBrush>");
    xaml.AppendLine(ind + "    </Border.BorderBrush>");
    xaml.AppendLine(ind + "    <Grid>");
    xaml.AppendLine(ind + "        <Grid.ColumnDefinitions>");
    xaml.AppendLine(ind + "            <ColumnDefinition Width=\"Auto\"/>");
    xaml.AppendLine(ind + "            <ColumnDefinition Width=\"*\"/>");
    xaml.AppendLine(ind + "            <ColumnDefinition Width=\"Auto\"/>");
    xaml.AppendLine(ind + "        </Grid.ColumnDefinitions>");
    
    if (!string.IsNullOrEmpty(icon))
    {
        xaml.AppendLine(ind + "        <Border Grid.Column=\"0\" Width=\"42\" Height=\"42\" CornerRadius=\"13\"");
        xaml.AppendLine(ind + "                Background=\"" + iconBg + "\" BorderBrush=\"#38FFFFFF\" BorderThickness=\"1\" VerticalAlignment=\"Center\">");
        xaml.AppendLine(ind + "            <TextBlock Text=\"" + EscapeXml(icon) + "\" FontSize=\"18\" Foreground=\"" + accentColor + "\"");
        xaml.AppendLine(ind + "                       HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>");
        xaml.AppendLine(ind + "        </Border>");
    }
    
    xaml.AppendLine(ind + "        <StackPanel Grid.Column=\"1\" VerticalAlignment=\"Center\" Margin=\"14,0,0,0\">");
    xaml.AppendLine(ind + "            <TextBlock Text=\"" + EscapeXml(title) + "\" FontSize=\"14.5\" FontWeight=\"SemiBold\" Foreground=\"#FFFFFF\"/>");
    if (!string.IsNullOrEmpty(subtitle))
    {
        xaml.AppendLine(ind + "            <TextBlock Text=\"" + EscapeXml(subtitle) + "\" FontSize=\"12\" Foreground=\"#B0CBD5E1\" Margin=\"0,2,0,0\"/>");
    }
    xaml.AppendLine(ind + "        </StackPanel>");
    
    xaml.AppendLine(ind + "        <StackPanel Grid.Column=\"2\" Orientation=\"Horizontal\" VerticalAlignment=\"Center\">");
    if (!string.IsNullOrEmpty(badge))
    {
        xaml.AppendLine(ind + "            <TextBlock Text=\"" + EscapeXml(badge) + "\" FontSize=\"12.5\" Foreground=\"#94A3B8\" VerticalAlignment=\"Center\" Margin=\"0,0,8,0\"/>");
    }
    xaml.AppendLine(ind + "            <TextBlock Text=\"›\" FontSize=\"20\" Foreground=\"#80FFFFFF\" VerticalAlignment=\"Center\"/>");
    xaml.AppendLine(ind + "        </StackPanel>");
    
    xaml.AppendLine(ind + "    </Grid>");
    xaml.AppendLine(ind + "</Border>");
}

// ═══════════════════════════════════════════════════════════
// LIQUID GLASS CARD - Apple visionOS / iOS 27 Spatial Glass
// ═══════════════════════════════════════════════════════════
private void GenerateGlassCard(StringBuilder xaml, Dictionary<string, string> p, XmlNode node, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string explicitBg = GetParam(p, "Background", "");
    string tint = GetParam(p, "Tint", "");
    string cornerRadius = GetParam(p, "CornerRadius", "26");
    string explicitBorder = GetParam(p, "BorderColor", GetParam(p, "BorderBrush", ""));
    string padding = GetParam(p, "Padding", "22");
    string margin = GetParam(p, "Margin", "0");
    string shadow = GetParam(p, "Shadow", "true").ToLowerInvariant();
    string name = GetParam(p, "Name", "");
    if (string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(GetParam(p, "onClick", "")))
        name = StableAutoName(node, "glasscard");

    Color tintCol = !string.IsNullOrEmpty(tint)
        ? UvelLiquidUI.ParseColor(tint, Colors.White)
        : Colors.White;

    string gradTop = string.Format("#2E{0:X2}{1:X2}{2:X2}", tintCol.R, tintCol.G, tintCol.B);
    string gradMid = string.Format("#15{0:X2}{1:X2}{2:X2}", tintCol.R, tintCol.G, tintCol.B);
    string gradBot = string.Format("#0B{0:X2}{1:X2}{2:X2}", tintCol.R, tintCol.G, tintCol.B);

    xaml.AppendLine(ind + "<Border" + (!string.IsNullOrEmpty(name) ? " Name=\"" + name + "\"" : "") +
                    BuildGridPlacementAttrs(p) +
                    " CornerRadius=\"" + EscapeXml(cornerRadius) + "\"" +
                    (!string.IsNullOrEmpty(explicitBg) ? " Background=\"" + ConvertToSolidColor(explicitBg) + "\"" : "") +
                    (!string.IsNullOrEmpty(explicitBorder) ? " BorderBrush=\"" + ConvertToSolidColor(explicitBorder) + "\"" : "") +
                    " BorderThickness=\"1\" Padding=\"" + EscapeXml(padding) + "\"" +
                    (!string.IsNullOrEmpty(margin) && margin != "0" ? " Margin=\"" + EscapeXml(margin) + "\"" : "") + ">");

    if (string.IsNullOrEmpty(explicitBg))
    {
        xaml.AppendLine(ind + "    <Border.Background>");
        xaml.AppendLine(ind + "        <LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"1,1\">");
        xaml.AppendLine(ind + "            <GradientStop Color=\"" + gradTop + "\" Offset=\"0.0\"/>");
        xaml.AppendLine(ind + "            <GradientStop Color=\"" + gradMid + "\" Offset=\"0.52\"/>");
        xaml.AppendLine(ind + "            <GradientStop Color=\"" + gradBot + "\" Offset=\"1.0\"/>");
        xaml.AppendLine(ind + "        </LinearGradientBrush>");
        xaml.AppendLine(ind + "    </Border.Background>");
    }

    if (string.IsNullOrEmpty(explicitBorder))
    {
        xaml.AppendLine(ind + "    <Border.BorderBrush>");
        xaml.AppendLine(ind + "        <LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0.85,1\">");
        xaml.AppendLine(ind + "            <GradientStop Color=\"#72FFFFFF\" Offset=\"0.0\"/>");
        xaml.AppendLine(ind + "            <GradientStop Color=\"#22FFFFFF\" Offset=\"0.45\"/>");
        xaml.AppendLine(ind + "            <GradientStop Color=\"#2894A3B8\" Offset=\"1.0\"/>");
        xaml.AppendLine(ind + "        </LinearGradientBrush>");
        xaml.AppendLine(ind + "    </Border.BorderBrush>");
    }

    if (shadow != "false" && shadow != "none")
    {
        xaml.AppendLine(ind + "    <Border.Effect>");
        xaml.AppendLine(ind + "        <DropShadowEffect Color=\"#020612\" BlurRadius=\"28\" ShadowDepth=\"10\" Direction=\"270\" Opacity=\"0.38\"/>");
        xaml.AppendLine(ind + "    </Border.Effect>");
    }
    
    if (node != null)
    {
        foreach (XmlNode child in node.ChildNodes)
        {
            if (child.NodeType == XmlNodeType.Element)
            {
                ConvertElement(child, xaml, indent + 1);
            }
        }
    }
    
    xaml.AppendLine(ind + "</Border>");
}

// ═══════════════════════════════════════════════════════════
// LIQUID DOCK - Floating iOS 27 / macOS Refractive Capsule Bar
// ═══════════════════════════════════════════════════════════
private void GenerateLiquidDock(StringBuilder xaml, Dictionary<string, string> p, XmlNode node, int indent)
{
    string ind = new string(' ', indent * 4);
    string padding = GetParam(p, "Padding", "14,10");
    string margin = GetParam(p, "Margin", "0,0,0,16");
    string radius = GetParam(p, "CornerRadius", "32");
    string name = GetParam(p, "Name", "");

    xaml.AppendLine(ind + "<Border" + (!string.IsNullOrEmpty(name) ? " Name=\"" + name + "\"" : "") +
                    BuildGridPlacementAttrs(p) +
                    " HorizontalAlignment=\"" + EscapeXml(GetParam(p, "HorizontalAlignment", "Center")) + "\"" +
                    " VerticalAlignment=\"" + EscapeXml(GetParam(p, "VerticalAlignment", "Bottom")) + "\"" +
                    " CornerRadius=\"" + EscapeXml(radius) + "\" Padding=\"" + EscapeXml(padding) + "\"" +
                    " Margin=\"" + EscapeXml(margin) + "\" BorderThickness=\"1\">");
    xaml.AppendLine(ind + "    <Border.Background>");
    xaml.AppendLine(ind + "        <LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0,1\">");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#36FFFFFF\" Offset=\"0.0\"/>");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#1C0F172A\" Offset=\"1.0\"/>");
    xaml.AppendLine(ind + "        </LinearGradientBrush>");
    xaml.AppendLine(ind + "    </Border.Background>");
    xaml.AppendLine(ind + "    <Border.BorderBrush>");
    xaml.AppendLine(ind + "        <LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0.7,1\">");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#82FFFFFF\" Offset=\"0.0\"/>");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#24FFFFFF\" Offset=\"1.0\"/>");
    xaml.AppendLine(ind + "        </LinearGradientBrush>");
    xaml.AppendLine(ind + "    </Border.BorderBrush>");
    xaml.AppendLine(ind + "    <Border.Effect>");
    xaml.AppendLine(ind + "        <DropShadowEffect Color=\"#000000\" BlurRadius=\"36\" ShadowDepth=\"14\" Opacity=\"0.55\"/>");
    xaml.AppendLine(ind + "    </Border.Effect>");
    xaml.AppendLine(ind + "    <StackPanel Orientation=\"Horizontal\" VerticalAlignment=\"Center\">");

    if (node != null)
    {
        foreach (XmlNode child in node.ChildNodes)
        {
            if (child.NodeType == XmlNodeType.Element)
            {
                ConvertElement(child, xaml, indent + 2);
            }
        }
    }

    xaml.AppendLine(ind + "    </StackPanel>");
    xaml.AppendLine(ind + "</Border>");
}

// ═══════════════════════════════════════════════════════════
// LIQUID PILL / GLASS BUTTON - Tactile Refractive Capsule
// ═══════════════════════════════════════════════════════════
private void GenerateGlassButton(StringBuilder xaml, Dictionary<string, string> p, XmlNode node, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string icon = GetParam(p, "Icon", "");
    string text = GetParam(p, "Text", GetParam(p, "Content", node != null ? node.InnerText.Trim() : ""));
    string accentColor = GetParam(p, "AccentColor", GetParam(p, "Tint", "#38BDF8"));
    string size = GetParam(p, "Size", "");
    string cornerRadius = GetParam(p, "CornerRadius", "22");
    string padding = GetParam(p, "Padding", !string.IsNullOrEmpty(text) ? "18,10" : "0");
    string margin = GetParam(p, "Margin", "0");
    string name = GetParam(p, "Name", "");
    if (string.IsNullOrEmpty(name) && node != null && !string.IsNullOrEmpty(GetParam(p, "onClick", "")))
    {
        string normalized = ConvertElementName(NormalizeUvelElementName(node.Name, node)).ToLowerInvariant();
        name = StableAutoName(node, normalized);
    }

    Color c = UvelLiquidUI.ParseColor(accentColor, Color.FromRgb(56, 189, 248));
    string topStop = string.Format("#64{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
    string botStop = string.Format("#2E{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
    string rimStop = string.Format("#90{0:X2}{1:X2}{2:X2}", Math.Min(255, c.R + 50), Math.Min(255, c.G + 50), Math.Min(255, c.B + 50));

    double sizeVal = 40;
    double.TryParse(string.IsNullOrEmpty(size) ? "40" : size, out sizeVal);

    xaml.Append(ind + "<Border" + (!string.IsNullOrEmpty(name) ? " Name=\"" + name + "\"" : ""));
    xaml.Append(BuildGridPlacementAttrs(p));
    if (!string.IsNullOrEmpty(size))
        xaml.Append(" Width=\"" + EscapeXml(size) + "\" Height=\"" + EscapeXml(size) + "\"");
    if (!string.IsNullOrEmpty(padding) && padding != "0")
        xaml.Append(" Padding=\"" + EscapeXml(padding) + "\"");
    if (!string.IsNullOrEmpty(margin) && margin != "0")
        xaml.Append(" Margin=\"" + EscapeXml(margin) + "\"");
    xaml.AppendLine(" CornerRadius=\"" + EscapeXml(cornerRadius) + "\" BorderThickness=\"1\" Cursor=\"Hand\">");

    xaml.AppendLine(ind + "    <Border.Background>");
    xaml.AppendLine(ind + "        <LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"1,1\">");
    xaml.AppendLine(ind + "            <GradientStop Color=\"" + topStop + "\" Offset=\"0.0\"/>");
    xaml.AppendLine(ind + "            <GradientStop Color=\"" + botStop + "\" Offset=\"1.0\"/>");
    xaml.AppendLine(ind + "        </LinearGradientBrush>");
    xaml.AppendLine(ind + "    </Border.Background>");
    xaml.AppendLine(ind + "    <Border.BorderBrush>");
    xaml.AppendLine(ind + "        <LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0.8,1\">");
    xaml.AppendLine(ind + "            <GradientStop Color=\"#88FFFFFF\" Offset=\"0.0\"/>");
    xaml.AppendLine(ind + "            <GradientStop Color=\"" + rimStop + "\" Offset=\"1.0\"/>");
    xaml.AppendLine(ind + "        </LinearGradientBrush>");
    xaml.AppendLine(ind + "    </Border.BorderBrush>");
    
    if (!string.IsNullOrEmpty(icon) && !string.IsNullOrEmpty(text))
    {
        xaml.AppendLine(ind + "    <StackPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\">");
        xaml.AppendLine(ind + "        <TextBlock Text=\"" + EscapeXml(icon) + "\" FontSize=\"14\" Foreground=\"#FFFFFF\" VerticalAlignment=\"Center\" Margin=\"0,0,8,0\"/>");
        xaml.AppendLine(ind + "        <TextBlock Text=\"" + EscapeXml(text) + "\" FontSize=\"13.5\" FontWeight=\"SemiBold\" Foreground=\"#FFFFFF\" VerticalAlignment=\"Center\"/>");
        xaml.AppendLine(ind + "    </StackPanel>");
    }
    else if (!string.IsNullOrEmpty(icon))
    {
        xaml.AppendLine(ind + "    <TextBlock Text=\"" + EscapeXml(icon) + "\" FontSize=\"" + (sizeVal * 0.44).ToString("F0") + "\" Foreground=\"#FFFFFF\"");
        xaml.AppendLine(ind + "               HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>");
    }
    else
    {
        xaml.AppendLine(ind + "    <TextBlock Text=\"" + EscapeXml(text) + "\" Foreground=\"#FFFFFF\"");
        xaml.AppendLine(ind + "               HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" FontSize=\"13.5\" FontWeight=\"SemiBold\"/>");
    }
    
    xaml.AppendLine(ind + "</Border>");
}

// ═══════════════════════════════════════════════════════════
// NAV ITEM - Windows 11 style  
// ═══════════════════════════════════════════════════════════
private void GenerateNavItem(StringBuilder xaml, Dictionary<string, string> p, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string icon = GetParam(p, "Icon", "🏠");
    string label = GetParam(p, "Label", "");
    string active = GetParam(p, "Active", "false").ToLower();
    string accentColor = GetParam(p, "AccentColor", "#0078D4");
    string name = GetParam(p, "Name", "");
    string gridCol = GetParam(p, "Grid.Column", "");

    bool isActive = active == "true";
    string bg = isActive ? GetAccentBackground(accentColor) : "#2D2D2D";
    string textColor = isActive ? "#FFFFFF" : "#AAAAAA";
    string borderCol = isActive ? ConvertToSolidColor(accentColor) : "#3D3D3D";

    xaml.AppendLine(ind + "<Border Margin=\"4,2\" CornerRadius=\"6\" Padding=\"0,8\"" + 
        (!string.IsNullOrEmpty(gridCol) ? " Grid.Column=\"" + gridCol + "\"" : "") +
        " Background=\"" + bg + "\" BorderBrush=\"" + borderCol + "\" BorderThickness=\"1\"" +
        (!string.IsNullOrEmpty(name) ? " Name=\"" + name + "\"" : "") +
        " Cursor=\"Hand\">");
    
    xaml.AppendLine(ind + "    <StackPanel HorizontalAlignment=\"Center\">");
    xaml.AppendLine(ind + "        <TextBlock Text=\"" + EscapeXml(icon) + "\" FontSize=\"18\" HorizontalAlignment=\"Center\"/>");
    
    if (!string.IsNullOrEmpty(label))
    {
        xaml.AppendLine(ind + "        <TextBlock Text=\"" + EscapeXml(label) + "\" FontSize=\"9\"");
        xaml.AppendLine(ind + "                   Foreground=\"" + textColor + "\" HorizontalAlignment=\"Center\" Margin=\"0,3,0,0\"/>");
    }
    
    xaml.AppendLine(ind + "    </StackPanel>");
    xaml.AppendLine(ind + "</Border>");
}

// ═══════════════════════════════════════════════════════════
// ICON BUTTON - Windows 11 style
// ═══════════════════════════════════════════════════════════
private void GenerateIconButton(StringBuilder xaml, Dictionary<string, string> p, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string icon = GetParam(p, "Icon", "⚙️");
    string size = GetParam(p, "Size", "36");
    string iconSize = GetParam(p, "IconSize", "16");
    string bg = GetParam(p, "Background", "#3D3D3D");
    string cornerRadius = GetParam(p, "CornerRadius", "6");
    string name = GetParam(p, "Name", "");

    bg = ConvertToSolidColor(bg);

    xaml.AppendLine(ind + "<Border" + (!string.IsNullOrEmpty(name) ? " Name=\"" + name + "\"" : "") + 
                    " Width=\"" + size + "\" Height=\"" + size + "\"");
    xaml.AppendLine(ind + "        CornerRadius=\"" + cornerRadius + "\" Background=\"" + bg + "\"");
    xaml.AppendLine(ind + "        BorderBrush=\"#4D4D4D\" BorderThickness=\"1\" Cursor=\"Hand\">");
    xaml.AppendLine(ind + "    <TextBlock Text=\"" + EscapeXml(icon) + "\" FontSize=\"" + iconSize + "\"");
    xaml.AppendLine(ind + "               HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>");
    xaml.AppendLine(ind + "</Border>");
}

// ═══════════════════════════════════════════════════════════
// AVATAR - Windows 11 style
// ═══════════════════════════════════════════════════════════
private void GenerateAvatar(StringBuilder xaml, Dictionary<string, string> p, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string icon = GetParam(p, "Icon", "👤");
    string size = GetParam(p, "Size", "36");
    string bg = GetParam(p, "Background", "#3D3D3D");
    string name = GetParam(p, "Name", "");

    double sizeVal = 36;
    double.TryParse(size, out sizeVal);

    bg = ConvertToSolidColor(bg);

    xaml.AppendLine(ind + "<Border" + (!string.IsNullOrEmpty(name) ? " Name=\"" + name + "\"" : "") + 
                    " Width=\"" + size + "\" Height=\"" + size + "\" CornerRadius=\"" + (sizeVal / 2).ToString("F0") + "\"");
    xaml.AppendLine(ind + "        Background=\"" + bg + "\" BorderBrush=\"#5D5D5D\" BorderThickness=\"1\">");
    xaml.AppendLine(ind + "    <TextBlock Text=\"" + EscapeXml(icon) + "\" FontSize=\"" + (sizeVal * 0.45).ToString("F0") + "\"");
    xaml.AppendLine(ind + "               HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>");
    xaml.AppendLine(ind + "</Border>");
}

// ═══════════════════════════════════════════════════════════
// DIVIDER - Windows 11 style
// ═══════════════════════════════════════════════════════════
private void GenerateDivider(StringBuilder xaml, Dictionary<string, string> p, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string color = GetParam(p, "Color", "#3D3D3D");
    string height = GetParam(p, "Height", "1");
    string margin = GetParam(p, "Margin", "0,8");

    color = ConvertToSolidColor(color);

    xaml.AppendLine(ind + "<Border Height=\"" + height + "\" Background=\"" + color + "\"");
    xaml.AppendLine(ind + "        Margin=\"" + margin + "\"/>");
}

// ═══════════════════════════════════════════════════════════
// STATUS INDICATOR - Windows 11 style
// ═══════════════════════════════════════════════════════════
private void GenerateStatusIndicator(StringBuilder xaml, Dictionary<string, string> p, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string status = GetParam(p, "Status", "active").ToLower();
    string size = GetParam(p, "Size", "8");
    string margin = GetParam(p, "Margin", "0");

    string color;
    switch (status)
    {
        case "active": case "online": case "success": color = "#4CAF50"; break;
        case "warning": case "away": case "busy": color = "#FFC107"; break;
        case "error": case "offline": case "danger": color = "#F44336"; break;
        default: color = "#808080"; break;
    }

    double sizeVal = 8;
    double.TryParse(size, out sizeVal);

    xaml.AppendLine(ind + "<Border Width=\"" + size + "\" Height=\"" + size + "\"");
    xaml.AppendLine(ind + "        CornerRadius=\"" + (sizeVal / 2).ToString("F0") + "\" Background=\"" + color + "\"" +
        (!string.IsNullOrEmpty(margin) && margin != "0" ? " Margin=\"" + margin + "\"" : "") + 
        " VerticalAlignment=\"Center\"/>");
}

// ═══════════════════════════════════════════════════════════
// BADGE - Windows 11 style
// ═══════════════════════════════════════════════════════════
private void GenerateBadge(StringBuilder xaml, Dictionary<string, string> p, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string text = GetParam(p, "Text", "");
    string count = GetParam(p, "Count", "0");
    string bg = GetParam(p, "Background", "#F44336");
    string fg = GetParam(p, "Foreground", "#FFFFFF");
    string size = GetParam(p, "Size", "18");
    string margin = GetParam(p, "Margin", "0");

    string displayText = !string.IsNullOrEmpty(text) ? text : count;
    
    int sizeInt = 18;
    int.TryParse(size, out sizeInt);

    bg = ConvertToSolidColor(bg);

    xaml.AppendLine(ind + "<Border MinWidth=\"" + size + "\" Height=\"" + size + "\"");
    xaml.AppendLine(ind + "        CornerRadius=\"" + (sizeInt / 2) + "\" Background=\"" + bg + "\"");
    xaml.AppendLine(ind + "        Padding=\"4,0\"" + 
                    (!string.IsNullOrEmpty(margin) && margin != "0" ? " Margin=\"" + margin + "\"" : "") + ">");
    xaml.AppendLine(ind + "    <TextBlock Text=\"" + EscapeXml(displayText) + "\" FontSize=\"10\" FontWeight=\"SemiBold\"");
    xaml.AppendLine(ind + "               Foreground=\"" + fg + "\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>");
    xaml.AppendLine(ind + "</Border>");
}

// ═══════════════════════════════════════════════════════════
// STATUS INDICATOR
// ═══════════════════════════════════════════════════════════


// ═══════════════════════════════════════════════════════════
// ICON BUTTON
// ═══════════════════════════════════════════════════════════


// ═══════════════════════════════════════════════════════════
// NAV ITEM
// ═══════════════════════════════════════════════════════════


// ═══════════════════════════════════════════════════════════
// SEARCH BAR
// ═══════════════════════════════════════════════════════════
// WpfUI.cs ichida GenerateSearchBar metodini BUTUNLAY almashtiring:

private void GenerateSearchBar(StringBuilder xaml, Dictionary<string, string> p, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string placeholder = GetParam(p, "Placeholder", "Search...");
    string icon = GetParam(p, "Icon", "🔍");
    string showButton = GetParam(p, "ShowButton", "true");
    string buttonIcon = GetParam(p, "ButtonIcon", "➤");
    string accentColor = GetParam(p, "AccentColor", "#0078D4");
    string name = GetParam(p, "Name", "");
    string height = GetParam(p, "Height", "44");

    accentColor = ConvertToSolidColor(accentColor);

    xaml.AppendLine(ind + "<Grid Margin=\"0,4,0,8\">");
    
    xaml.AppendLine(ind + "    <Border Height=\"" + height + "\" CornerRadius=\"6\" Background=\"#2D2D2D\"");
    xaml.AppendLine(ind + "            BorderBrush=\"#4D4D4D\" BorderThickness=\"1\">");
    xaml.AppendLine(ind + "        <Grid>");
    xaml.AppendLine(ind + "            <Grid.ColumnDefinitions>");
    xaml.AppendLine(ind + "                <ColumnDefinition Width=\"40\"/>");
    xaml.AppendLine(ind + "                <ColumnDefinition Width=\"*\"/>");
    if (showButton.ToLower() == "true")
    {
        xaml.AppendLine(ind + "                <ColumnDefinition Width=\"Auto\"/>");
    }
    xaml.AppendLine(ind + "            </Grid.ColumnDefinitions>");
    
    xaml.AppendLine(ind + "            <TextBlock Grid.Column=\"0\" Text=\"" + EscapeXml(icon) + "\" FontSize=\"14\"");
    xaml.AppendLine(ind + "                       Foreground=\"#808080\"");
    xaml.AppendLine(ind + "                       HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>");
    
    xaml.AppendLine(ind + "            <TextBox" + (!string.IsNullOrEmpty(name) ? " Name=\"" + name + "\"" : "") +
                    " Grid.Column=\"1\"");
    xaml.AppendLine(ind + "                     Background=\"Transparent\" Foreground=\"#FFFFFF\"");
    xaml.AppendLine(ind + "                     BorderThickness=\"0\" VerticalAlignment=\"Center\"");
    xaml.AppendLine(ind + "                     VerticalContentAlignment=\"Center\" FontSize=\"14\"/>");
    
    xaml.AppendLine(ind + "            <TextBlock Grid.Column=\"1\" Text=\"" + EscapeXml(placeholder) + "\"");
    xaml.AppendLine(ind + "                       Foreground=\"#808080\" FontSize=\"14\"");
    xaml.AppendLine(ind + "                       VerticalAlignment=\"Center\"");
    xaml.AppendLine(ind + "                       IsHitTestVisible=\"False\"/>");
    
    if (showButton.ToLower() == "true")
    {
        xaml.AppendLine(ind + "            <Border Grid.Column=\"2\" Width=\"32\" Height=\"32\" CornerRadius=\"4\"");
        xaml.AppendLine(ind + "                    Background=\"" + accentColor + "\" Margin=\"0,0,6,0\" Cursor=\"Hand\">");
        xaml.AppendLine(ind + "                <TextBlock Text=\"" + EscapeXml(buttonIcon) + "\" FontSize=\"12\" Foreground=\"#FFFFFF\"");
        xaml.AppendLine(ind + "                           HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>");
        xaml.AppendLine(ind + "            </Border>");
    }
    
    xaml.AppendLine(ind + "        </Grid>");
    xaml.AppendLine(ind + "    </Border>");
    xaml.AppendLine(ind + "</Grid>");
}

// ═══════════════════════════════════════════════════════════
// DIVIDER
// ═══════════════════════════════════════════════════════════
private void GenerateWin11Button(StringBuilder xaml, Dictionary<string, string> p, int indent)
{
    string ind = new string(' ', indent * 4);
    
    string text = GetParam(p, "Text", "Button");
    string icon = GetParam(p, "Icon", "");
    string bg = GetParam(p, "Background", "#FFFFFF08");
    string fg = GetParam(p, "Foreground", "#FFFFFF");
    string cornerRadius = GetParam(p, "CornerRadius", "6");
    string padding = GetParam(p, "Padding", "14,8");
    string name = GetParam(p, "Name", "");

    xaml.AppendLine(ind + "<Border" + (!string.IsNullOrEmpty(name) ? " Name=\"" + name + "\"" : "") +
                    " CornerRadius=\"" + cornerRadius + "\" Background=\"" + bg + "\"");
    xaml.AppendLine(ind + "        BorderBrush=\"#FFFFFF0A\" BorderThickness=\"1\" Padding=\"" + padding + "\" Cursor=\"Hand\">");
    
    if (!string.IsNullOrEmpty(icon) && !string.IsNullOrEmpty(text))
    {
        xaml.AppendLine(ind + "    <StackPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Center\">");
        xaml.AppendLine(ind + "        <TextBlock Text=\"" + EscapeXml(icon) + "\" FontSize=\"14\" Margin=\"0,0,6,0\" VerticalAlignment=\"Center\"/>");
        xaml.AppendLine(ind + "        <TextBlock Text=\"" + EscapeXml(text) + "\" Foreground=\"" + fg + "\" FontSize=\"13\" VerticalAlignment=\"Center\"/>");
        xaml.AppendLine(ind + "    </StackPanel>");
    }
    else if (!string.IsNullOrEmpty(icon))
    {
        xaml.AppendLine(ind + "    <TextBlock Text=\"" + EscapeXml(icon) + "\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>");
    }
    else
    {
        xaml.AppendLine(ind + "    <TextBlock Text=\"" + EscapeXml(text) + "\" Foreground=\"" + fg + "\" FontSize=\"13\" HorizontalAlignment=\"Center\"/>");
    }
    
    xaml.AppendLine(ind + "</Border>");
}

private string GetParam(Dictionary<string, string> p, string key, string defaultValue)
{
    if (p.ContainsKey(key) && !string.IsNullOrEmpty(p[key]))
        return p[key];
    return defaultValue;
}
        
private void ConvertPropertyElement(XmlNode node, StringBuilder xaml, int indent)
{
    string indentStr = new string(' ', indent * 4);

    xaml.AppendLine(indentStr + "<" + node.Name + ">");

    foreach (XmlNode child in node.ChildNodes)
    {
        if (child.NodeType == XmlNodeType.Element)
        {
            ConvertNativeXamlElement(child, xaml, indent + 1);
        }
    }

    xaml.AppendLine(indentStr + "</" + node.Name + ">");
}
private void ConvertNativeXamlElement(XmlNode node, StringBuilder xaml, int indent)
{
    if (node == null || node.NodeType != XmlNodeType.Element) return;

    string indentStr = new string(' ', indent * 4);
    string tagName = node.Name;

    xaml.Append(indentStr + "<" + tagName);

    if (node.Attributes != null)
    {
        foreach (XmlAttribute attr in node.Attributes)
        {
            xaml.Append(" " + attr.Name + "=\"" + EscapeXml(attr.Value) + "\"");
        }
    }

    bool hasChildren = false;
    foreach (XmlNode child in node.ChildNodes)
    {
        if (child.NodeType == XmlNodeType.Element)
        {
            hasChildren = true;
            break;
        }
    }

    if (hasChildren)
    {
        xaml.AppendLine(">");
        foreach (XmlNode child in node.ChildNodes)
        {
            if (child.NodeType == XmlNodeType.Element)
            {
                ConvertNativeXamlElement(child, xaml, indent + 1);
            }
        }
        xaml.AppendLine(indentStr + "</" + tagName + ">");
    }
    else if (!string.IsNullOrWhiteSpace(node.InnerText))
    {
        xaml.AppendLine(">" + EscapeXml(node.InnerText.Trim()) + "</" + tagName + ">");
    }
    else
    {
        xaml.AppendLine(" />");
    }
}
private void ConvertNativeElement(XmlNode node, StringBuilder xaml, int indent)
{
    string indentStr = new string(' ', indent * 4);
    string elementName = ConvertElementName(node.Name);

    xaml.Append(indentStr + "<" + elementName);

    // Standard attributlarni qo'shish
    if (node.Attributes != null)
    {
        foreach (XmlAttribute attr in node.Attributes)
        {
            string lowerName = attr.Name.ToLower();

            // Skip custom Uvel attributes
            if (lowerName == "onclick" || lowerName == "hovercolor" ||
                lowerName == "pressedcolor" || lowerName == "cornerradius" ||
                lowerName == "shadow" || lowerName == "focusbordercolor" ||
                lowerName == "placeholder" || lowerName == "placeholdercolor" ||
                lowerName == "hoverbordercolor" || lowerName == "accentbottom" ||
                lowerName == "disabledbackground" || lowerName == "disabledforeground" ||
                lowerName == "danger" || lowerName == "multiline" ||
                lowerName == "selectionbrush" || lowerName == "caretbrush")
            {
                continue;
            }

            string xamlAttr = ConvertAttributeToXaml(elementName, attr.Name, attr.Value);
            if (!string.IsNullOrEmpty(xamlAttr)) xaml.Append(xamlAttr);
        }
    }

    // Children
    bool hasChildren = false;
    foreach (XmlNode child in node.ChildNodes)
    {
        if (child.NodeType == XmlNodeType.Element)
        {
            hasChildren = true;
            break;
        }
    }

    if (hasChildren)
    {
        xaml.AppendLine(">");

        foreach (XmlNode child in node.ChildNodes)
        {
            if (child.NodeType == XmlNodeType.Element)
            {
                // Property elements (Button.Background) - native pass
                if (child.Name.Contains("."))
                {
                    ConvertPropertyElement(child, xaml, indent + 1);
                }
                else
                {
                    ConvertElement(child, xaml, indent + 1);
                }
            }
        }

        xaml.AppendLine(indentStr + "</" + elementName + ">");
    }
    else if (!string.IsNullOrWhiteSpace(node.InnerText) && !node.Name.Contains("."))
    {
        xaml.AppendLine(">" + EscapeXml(node.InnerText.Trim()) + "</" + elementName + ">");
    }
    else
    {
        xaml.AppendLine(" />");
    }
}

// ---------------------------------------------------------
// CUSTOM COMPONENT GENERATORS
// ---------------------------------------------------------

// ConvertCustomButton metodini BUTUNLAY almashtiring:

private void ConvertCustomButton(XmlNode node, StringBuilder xaml, string indentStr)
{
    // Default ranglar — FAQAT 6 xonali HEX!
    string bg = GetAttribute(node, "Background", "#34C759");
    string fg = GetAttribute(node, "Foreground", "#FFFFFF");
    string radius = GetAttribute(node, "CornerRadius", "18");
    string hover = GetAttribute(node, "HoverColor", "#2DBA51");
    string pressed = GetAttribute(node, "PressedColor", "#249A43");
    string border = GetAttribute(node, "BorderBrush", "#34C759");
    string thick = GetAttribute(node, "BorderThickness", "1");
    string padding = GetAttribute(node, "Padding", "18,10");
    string content = GetAttribute(node, "Content", node.InnerText.Trim());
    string name = GetAttribute(node, "Name", "");
    if (string.IsNullOrEmpty(name)) name = GetAttribute(node, "x:Name", "");
    string onClickForAutoName = GetAttribute(node, "onClick", "");
    if (string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(onClickForAutoName))
    {
        name = StableAutoName(node, "button");
    }
    string width = GetAttribute(node, "Width", "Auto");
    string height = GetAttribute(node, "Height", "Auto");
    string margin = GetAttribute(node, "Margin", "0");
    string fontSize = GetAttribute(node, "FontSize", "14");
    string fontWeight = GetAttribute(node, "FontWeight", "Normal");
    string cursor = GetAttribute(node, "Cursor", "Hand");
    string shadow = GetAttribute(node, "Shadow", "false");
    string focusBorder = GetAttribute(node, "FocusBorderColor", "#0078D4");
    string disabledBg = GetAttribute(node, "DisabledBackground", "#2D2D2D");
    string disabledFg = GetAttribute(node, "DisabledForeground", "#6D6D6D");
    string fontFamily = GetAttribute(node, "FontFamily", "Segoe UI");
    string isEnabled = GetAttribute(node, "IsEnabled", "True");
    string opacity = GetAttribute(node, "Opacity", "1");

    // Agar rang berilmagan bo'lsa — Windows 11 default
    if (string.IsNullOrEmpty(bg)) bg = "#3D3D3D";
    if (string.IsNullOrEmpty(hover)) hover = "#4D4D4D";
    if (string.IsNullOrEmpty(pressed)) pressed = "#2D2D2D";
    if (string.IsNullOrEmpty(border)) border = "#5D5D5D";

    // 8 xonali ranglarni convert qilish
    bg = ConvertToSolidColor(bg);
    hover = ConvertToSolidColor(hover);
    pressed = ConvertToSolidColor(pressed);
    border = ConvertToSolidColor(border);
    fg = ConvertToSolidColor(fg);

    xaml.AppendLine(indentStr + "<Button");
    if (!string.IsNullOrEmpty(name)) xaml.AppendLine(indentStr + "    Name=\"" + name + "\"");
    xaml.AppendLine(indentStr + "    Width=\"" + width + "\" Height=\"" + height + "\"");
    xaml.AppendLine(indentStr + "    Margin=\"" + margin + "\"");
    xaml.AppendLine(indentStr + "    FontSize=\"" + fontSize + "\" FontWeight=\"" + fontWeight + "\"");
    xaml.AppendLine(indentStr + "    FontFamily=\"" + fontFamily + "\"");
    xaml.AppendLine(indentStr + "    Foreground=\"" + fg + "\"");
    xaml.AppendLine(indentStr + "    Cursor=\"" + cursor + "\"");
    if (opacity != "1") xaml.AppendLine(indentStr + "    Opacity=\"" + opacity + "\"");
    xaml.AppendLine(indentStr + "    IsEnabled=\"" + isEnabled + "\">");

    xaml.AppendLine(indentStr + "    <Button.Template>");
    xaml.AppendLine(indentStr + "        <ControlTemplate TargetType=\"Button\">");

    if (shadow.ToLower() == "true")
    {
        xaml.AppendLine(indentStr + "            <Border Padding=\"0,0,2,2\">");
        xaml.AppendLine(indentStr + "                <Border.Effect>");
        xaml.AppendLine(indentStr + "                    <DropShadowEffect Color=\"#000000\" BlurRadius=\"8\" ShadowDepth=\"2\" Opacity=\"0.3\" Direction=\"270\"/>");
        xaml.AppendLine(indentStr + "                </Border.Effect>");
    }

    xaml.AppendLine(indentStr + "            <Border x:Name=\"ButtonBorder\"");
    xaml.AppendLine(indentStr + "                    Background=\"" + bg + "\"");
    xaml.AppendLine(indentStr + "                    CornerRadius=\"" + radius + "\"");
    xaml.AppendLine(indentStr + "                    BorderBrush=\"" + border + "\"");
    xaml.AppendLine(indentStr + "                    BorderThickness=\"" + thick + "\"");
    xaml.AppendLine(indentStr + "                    SnapsToDevicePixels=\"True\">");
    xaml.AppendLine(indentStr + "                <ContentPresenter x:Name=\"ContentArea\"");
    xaml.AppendLine(indentStr + "                                  HorizontalAlignment=\"Center\"");
    xaml.AppendLine(indentStr + "                                  VerticalAlignment=\"Center\"");
    xaml.AppendLine(indentStr + "                                  Margin=\"" + padding + "\"/>");
    xaml.AppendLine(indentStr + "            </Border>");

    if (shadow.ToLower() == "true")
    {
        xaml.AppendLine(indentStr + "            </Border>");
    }

    xaml.AppendLine(indentStr + "            <ControlTemplate.Triggers>");

    xaml.AppendLine(indentStr + "                <Trigger Property=\"IsMouseOver\" Value=\"True\">");
    xaml.AppendLine(indentStr + "                    <Setter TargetName=\"ButtonBorder\" Property=\"Background\" Value=\"" + hover + "\"/>");
    xaml.AppendLine(indentStr + "                </Trigger>");

    xaml.AppendLine(indentStr + "                <Trigger Property=\"IsPressed\" Value=\"True\">");
    xaml.AppendLine(indentStr + "                    <Setter TargetName=\"ButtonBorder\" Property=\"Background\" Value=\"" + pressed + "\"/>");
    xaml.AppendLine(indentStr + "                </Trigger>");

    xaml.AppendLine(indentStr + "                <Trigger Property=\"IsFocused\" Value=\"True\">");
    xaml.AppendLine(indentStr + "                    <Setter TargetName=\"ButtonBorder\" Property=\"BorderBrush\" Value=\"" + focusBorder + "\"/>");
    xaml.AppendLine(indentStr + "                </Trigger>");

    xaml.AppendLine(indentStr + "                <Trigger Property=\"IsEnabled\" Value=\"False\">");
    xaml.AppendLine(indentStr + "                    <Setter TargetName=\"ButtonBorder\" Property=\"Background\" Value=\"" + disabledBg + "\"/>");
    xaml.AppendLine(indentStr + "                    <Setter TargetName=\"ButtonBorder\" Property=\"BorderBrush\" Value=\"#3D3D3D\"/>");
    xaml.AppendLine(indentStr + "                    <Setter Property=\"Foreground\" Value=\"" + disabledFg + "\"/>");
    xaml.AppendLine(indentStr + "                </Trigger>");

    xaml.AppendLine(indentStr + "            </ControlTemplate.Triggers>");
    xaml.AppendLine(indentStr + "        </ControlTemplate>");
    xaml.AppendLine(indentStr + "    </Button.Template>");

    if (!string.IsNullOrEmpty(content))
    {
        xaml.AppendLine(indentStr + "    " + EscapeXml(content));
    }

    xaml.AppendLine(indentStr + "</Button>");
}

/// <summary>
/// 8 xonali HEX ranglarni 6 xonali SOLID ranglarga aylantiradi
/// #AARRGGBB yoki #RRGGBBAA formatlarini qo'llab-quvvatlaydi
/// </summary>
private string ConvertToSolidColor(string color)
{
    if (string.IsNullOrEmpty(color)) return "#2D2D2D";
    
    color = color.Trim();
    
    // Transparent — dark gray ga aylantirish
    if (color.ToLower() == "transparent") return "Transparent";
    
    // Agar # bilan boshlanmasa
    if (!color.StartsWith("#")) 
    {
        // Named colors (White, Black, etc.) — qaytarish
        return color;
    }
    
    // Agar 4 xonali (#ARGB) — kengaytirish
    if (color.Length == 5)
    {
        // #ARGB -> #AARRGGBB
        char a = color[1];
        char r = color[2];
        char g = color[3];
        char b = color[4];
        color = "#" + a + a + r + r + g + g + b + b;
    }
    
    // Agar 3 xonali (#RGB) — kengaytirish
    if (color.Length == 4)
    {
        char r = color[1];
        char g = color[2];
        char b = color[3];
        return "#" + r + r + g + g + b + b;
    }
    
    // Agar 6 xonali (#RRGGBB) — qaytarish
    if (color.Length == 7)
    {
        return color;
    }
    
    // Agar 8 xonali (#AARRGGBB yoki CSS-style #RRGGBBAA) -> haqiqiy WPF #AARRGGBB shaffof rangga o'tkazish!
    // Apple Liquid Glass shaffofligi va ustma-ust nurlanish (aurora/refraction) ishlashi uchun!
    if (color.Length == 9)
    {
        Color parsed = UvelLiquidUI.ParseColor(color, Color.FromRgb(45, 45, 45));
        return string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", parsed.A, parsed.R, parsed.G, parsed.B);
    }
    
    return color;
}

/// <summary>
/// Foreground rangni background bilan blend qilib solid rang yaratish
/// </summary>
private string BlendWithBackground(string foregroundHex, int alpha, string backgroundHex)
{
    try
    {
        // Foreground RGB
        int fR = Convert.ToInt32(foregroundHex.Substring(0, 2), 16);
        int fG = Convert.ToInt32(foregroundHex.Substring(2, 2), 16);
        int fB = Convert.ToInt32(foregroundHex.Substring(4, 2), 16);
        
        // Background RGB
        int bR = Convert.ToInt32(backgroundHex.Substring(0, 2), 16);
        int bG = Convert.ToInt32(backgroundHex.Substring(2, 2), 16);
        int bB = Convert.ToInt32(backgroundHex.Substring(4, 2), 16);
        
        // Alpha 0-255 -> 0.0-1.0
        double a = alpha / 255.0;
        
        // Blend formula: result = foreground * alpha + background * (1 - alpha)
        int rR = (int)(fR * a + bR * (1.0 - a));
        int rG = (int)(fG * a + bG * (1.0 - a));
        int rB = (int)(fB * a + bB * (1.0 - a));
        
        // Clamp to 0-255
        rR = Math.Max(0, Math.Min(255, rR));
        rG = Math.Max(0, Math.Min(255, rG));
        rB = Math.Max(0, Math.Min(255, rB));
        
        return string.Format("#{0:X2}{1:X2}{2:X2}", rR, rG, rB);
    }
    catch
    {
        return "#3D3D3D";
    }
}

private void ConvertCustomTextBox(XmlNode node, StringBuilder xaml, string indentStr, string type)
{
    string bg = GetAttribute(node, "Background", "#2D2D2D");
    string fg = GetAttribute(node, "Foreground", "#FFFFFF");
    string radius = GetAttribute(node, "CornerRadius", "6");
    string border = GetAttribute(node, "BorderBrush", "#5D5D5D");
    string thick = GetAttribute(node, "BorderThickness", "1");
    string padding = GetAttribute(node, "Padding", "10,8");
    string placeholder = GetAttribute(node, "Placeholder", "");
    string name = GetAttribute(node, "Name", "");
    if (string.IsNullOrEmpty(name)) name = GetAttribute(node, "x:Name", "");
    if (string.IsNullOrEmpty(name))
    {
        name = StableAutoName(node, type.ToLowerInvariant());
    }
    string width = GetAttribute(node, "Width", "Auto");
    string height = GetAttribute(node, "Height", "Auto");
    string margin = GetAttribute(node, "Margin", "0");
    string text = GetAttribute(node, "Text", "");
    string fontSize = GetAttribute(node, "FontSize", "14");
    string fontFamily = GetAttribute(node, "FontFamily", "Segoe UI");
    string focusBorder = GetAttribute(node, "FocusBorderColor", "#0078D4");
    string hoverBorder = GetAttribute(node, "HoverBorderColor", "#7D7D7D");
    string selectionBrush = GetAttribute(node, "SelectionBrush", "#0078D4");
    string caretBrush = GetAttribute(node, "CaretBrush", "#FFFFFF");
    string multiline = GetAttribute(node, "Multiline", "false");
    string wrap = GetAttribute(node, "TextWrapping", "NoWrap");

    // 8 xonali ranglarni convert qilish
    bg = ConvertToSolidColor(bg);
    fg = ConvertToSolidColor(fg);
    border = ConvertToSolidColor(border);
    hoverBorder = ConvertToSolidColor(hoverBorder);

    if (multiline.ToLower() == "true") wrap = "Wrap";

    xaml.AppendLine(indentStr + "<Border Width=\"" + width + "\" Height=\"" + height + "\"");
    xaml.AppendLine(indentStr + "        Margin=\"" + margin + "\" Background=\"Transparent\">");

    xaml.AppendLine(indentStr + "    <" + type);
    if (!string.IsNullOrEmpty(name)) xaml.AppendLine(indentStr + "        Name=\"" + name + "\"");
    if (!string.IsNullOrEmpty(text) && type == "TextBox") xaml.AppendLine(indentStr + "        Text=\"" + EscapeXml(text) + "\"");
    xaml.AppendLine(indentStr + "        FontSize=\"" + fontSize + "\"");
    xaml.AppendLine(indentStr + "        FontFamily=\"" + fontFamily + "\"");
    xaml.AppendLine(indentStr + "        Foreground=\"" + fg + "\"");
    xaml.AppendLine(indentStr + "        Background=\"Transparent\"");
    xaml.AppendLine(indentStr + "        BorderThickness=\"0\"");
    xaml.AppendLine(indentStr + "        CaretBrush=\"" + caretBrush + "\"");
    xaml.AppendLine(indentStr + "        SelectionBrush=\"" + selectionBrush + "\"");
    xaml.AppendLine(indentStr + "        VerticalContentAlignment=\"Center\"");
    if (type == "TextBox")
    {
        xaml.AppendLine(indentStr + "        TextWrapping=\"" + wrap + "\"");
        if (multiline.ToLower() == "true")
        {
            xaml.AppendLine(indentStr + "        AcceptsReturn=\"True\"");
        }
    }
    xaml.AppendLine(indentStr + "        >");

    xaml.AppendLine(indentStr + "        <" + type + ".Style>");
    xaml.AppendLine(indentStr + "            <Style TargetType=\"{x:Type " + type + "}\">");
    xaml.AppendLine(indentStr + "                <Setter Property=\"Template\">");
    xaml.AppendLine(indentStr + "                    <Setter.Value>");
    xaml.AppendLine(indentStr + "                        <ControlTemplate TargetType=\"{x:Type " + type + "}\">");

    xaml.AppendLine(indentStr + "                            <Border x:Name=\"OuterBorder\"");
    xaml.AppendLine(indentStr + "                                    Background=\"" + bg + "\"");
    xaml.AppendLine(indentStr + "                                    CornerRadius=\"" + radius + "\"");
    xaml.AppendLine(indentStr + "                                    BorderBrush=\"" + border + "\"");
    xaml.AppendLine(indentStr + "                                    BorderThickness=\"" + thick + "\">");
    xaml.AppendLine(indentStr + "                                <Grid>");

    // Placeholder
    if (!string.IsNullOrEmpty(placeholder) && type == "TextBox")
    {
        xaml.AppendLine(indentStr + "                                    <TextBlock x:Name=\"PlaceholderText\"");
        xaml.AppendLine(indentStr + "                                               Text=\"" + EscapeXml(placeholder) + "\"");
        xaml.AppendLine(indentStr + "                                               Foreground=\"#808080\"");
        xaml.AppendLine(indentStr + "                                               Margin=\"" + padding + "\"");
        xaml.AppendLine(indentStr + "                                               VerticalAlignment=\"Center\"");
        xaml.AppendLine(indentStr + "                                               IsHitTestVisible=\"False\"");
        xaml.AppendLine(indentStr + "                                               Visibility=\"Collapsed\"/>");
    }

    xaml.AppendLine(indentStr + "                                    <ScrollViewer x:Name=\"PART_ContentHost\"");
    xaml.AppendLine(indentStr + "                                                  Margin=\"" + padding + "\"");
    xaml.AppendLine(indentStr + "                                                  VerticalAlignment=\"Center\"");
    xaml.AppendLine(indentStr + "                                                  Focusable=\"False\"/>");

    xaml.AppendLine(indentStr + "                                </Grid>");
    xaml.AppendLine(indentStr + "                            </Border>");

    // Triggers
    xaml.AppendLine(indentStr + "                            <ControlTemplate.Triggers>");

    if (!string.IsNullOrEmpty(placeholder) && type == "TextBox")
    {
        xaml.AppendLine(indentStr + "                                <Trigger Property=\"Text\" Value=\"\">");
        xaml.AppendLine(indentStr + "                                    <Setter TargetName=\"PlaceholderText\" Property=\"Visibility\" Value=\"Visible\"/>");
        xaml.AppendLine(indentStr + "                                </Trigger>");
    }

    xaml.AppendLine(indentStr + "                                <Trigger Property=\"IsMouseOver\" Value=\"True\">");
    xaml.AppendLine(indentStr + "                                    <Setter TargetName=\"OuterBorder\" Property=\"BorderBrush\" Value=\"" + hoverBorder + "\"/>");
    xaml.AppendLine(indentStr + "                                </Trigger>");

    xaml.AppendLine(indentStr + "                                <Trigger Property=\"IsKeyboardFocused\" Value=\"True\">");
    xaml.AppendLine(indentStr + "                                    <Setter TargetName=\"OuterBorder\" Property=\"BorderBrush\" Value=\"" + focusBorder + "\"/>");
    xaml.AppendLine(indentStr + "                                </Trigger>");

    xaml.AppendLine(indentStr + "                                <Trigger Property=\"IsEnabled\" Value=\"False\">");
    xaml.AppendLine(indentStr + "                                    <Setter TargetName=\"OuterBorder\" Property=\"Background\" Value=\"#252525\"/>");
    xaml.AppendLine(indentStr + "                                    <Setter TargetName=\"OuterBorder\" Property=\"BorderBrush\" Value=\"#3D3D3D\"/>");
    xaml.AppendLine(indentStr + "                                    <Setter Property=\"Foreground\" Value=\"#6D6D6D\"/>");
    xaml.AppendLine(indentStr + "                                </Trigger>");

    xaml.AppendLine(indentStr + "                            </ControlTemplate.Triggers>");
    xaml.AppendLine(indentStr + "                        </ControlTemplate>");
    xaml.AppendLine(indentStr + "                    </Setter.Value>");
    xaml.AppendLine(indentStr + "                </Setter>");
    xaml.AppendLine(indentStr + "            </Style>");
    xaml.AppendLine(indentStr + "        </" + type + ".Style>");
    xaml.AppendLine(indentStr + "    </" + type + ">");
    xaml.AppendLine(indentStr + "</Border>");
}

private void ConvertContextMenu(XmlNode node, StringBuilder xaml, int indent)
{
    if (node == null) return;
    string ind = new string(' ', indent * 4);

    string bgColor = GetAttribute(node, "Background", "#2C2C2C");
    string fgColor = GetAttribute(node, "Foreground", "#FFFFFF");
    string hoverBg = GetAttribute(node, "HoverBackground", "#FFFFFF14");
    string radius = GetAttribute(node, "CornerRadius", "8");
    string borderColor = GetAttribute(node, "BorderBrush", "#FFFFFF14");
    string shadowOpacity = GetAttribute(node, "ShadowOpacity", "0.32");
    string accentColor = GetAttribute(node, "AccentColor", "#60CDFF");
    string fontSize = GetAttribute(node, "FontSize", "14");
    string fontFamily = GetAttribute(node, "FontFamily", "Segoe UI");
    string menuPadding = GetAttribute(node, "MenuPadding", "4");
    string itemHeight = GetAttribute(node, "ItemHeight", "36");
    string iconSize = GetAttribute(node, "IconSize", "16");

    // Context Menu container
    xaml.AppendLine(ind + "<ContextMenu>");
    xaml.AppendLine(ind + "    <ContextMenu.Template>");
    xaml.AppendLine(ind + "        <ControlTemplate TargetType=\"ContextMenu\">");

    // Outer shadow border
    xaml.AppendLine(ind + "            <Border Padding=\"8\">");
    xaml.AppendLine(ind + "                <Border.Effect>");
    xaml.AppendLine(ind + "                    <DropShadowEffect Color=\"#000000\" BlurRadius=\"16\" ShadowDepth=\"4\" Opacity=\"" + shadowOpacity + "\" Direction=\"270\"/>");
    xaml.AppendLine(ind + "                </Border.Effect>");

    // Main background border
    xaml.AppendLine(ind + "                <Border Background=\"" + bgColor + "\"");
    xaml.AppendLine(ind + "                        CornerRadius=\"" + radius + "\"");
    xaml.AppendLine(ind + "                        BorderBrush=\"" + borderColor + "\"");
    xaml.AppendLine(ind + "                        BorderThickness=\"1\"");
    xaml.AppendLine(ind + "                        Padding=\"" + menuPadding + "\"");
    xaml.AppendLine(ind + "                        SnapsToDevicePixels=\"True\">");

    // Acrylic overlay effect
    xaml.AppendLine(ind + "                    <Border CornerRadius=\"" + radius + "\" Background=\"#0AFFFFFF\">");
    xaml.AppendLine(ind + "                        <StackPanel IsItemsHost=\"True\"/>");
    xaml.AppendLine(ind + "                    </Border>");

    xaml.AppendLine(ind + "                </Border>");
    xaml.AppendLine(ind + "            </Border>");
    xaml.AppendLine(ind + "        </ControlTemplate>");
    xaml.AppendLine(ind + "    </ContextMenu.Template>");

    // Menu Items
    foreach (XmlNode child in node.ChildNodes)
    {
        if (child.NodeType != XmlNodeType.Element) continue;

        if (child.Name == "MenuItem")
        {
            string header = GetAttribute(child, "Header", "");
            string icon = GetAttribute(child, "Icon", "");
            string shortcut = GetAttribute(child, "Shortcut", "");
            string onClick = GetAttribute(child, "onClick", "");
            string itemFg = GetAttribute(child, "Foreground", fgColor);
            string danger = GetAttribute(child, "Danger", "false");

            if (danger.ToLower() == "true") itemFg = "#FF4444";

            xaml.AppendLine(ind + "    <MenuItem Header=\"" + EscapeXml(header) + "\">");
            xaml.AppendLine(ind + "        <MenuItem.Template>");
            xaml.AppendLine(ind + "            <ControlTemplate TargetType=\"MenuItem\">");

            // Item border
            xaml.AppendLine(ind + "                <Border x:Name=\"ItemBorder\"");
            xaml.AppendLine(ind + "                        Height=\"" + itemHeight + "\"");
            xaml.AppendLine(ind + "                        Padding=\"12,0\"");
            xaml.AppendLine(ind + "                        Background=\"Transparent\"");
            xaml.AppendLine(ind + "                        CornerRadius=\"4\"");
            xaml.AppendLine(ind + "                        Margin=\"0,1\">");

            xaml.AppendLine(ind + "                    <Grid>");
            xaml.AppendLine(ind + "                        <Grid.ColumnDefinitions>");
            xaml.AppendLine(ind + "                            <ColumnDefinition Width=\"" + iconSize + "\"/>");
            xaml.AppendLine(ind + "                            <ColumnDefinition Width=\"12\"/>");
            xaml.AppendLine(ind + "                            <ColumnDefinition Width=\"*\"/>");
            xaml.AppendLine(ind + "                            <ColumnDefinition Width=\"Auto\"/>");
            xaml.AppendLine(ind + "                        </Grid.ColumnDefinitions>");

            // Icon column
            if (!string.IsNullOrEmpty(icon))
            {
                xaml.AppendLine(ind + "                        <TextBlock Grid.Column=\"0\" Text=\"" + EscapeXml(icon) + "\"");
                xaml.AppendLine(ind + "                                   FontFamily=\"Segoe MDL2 Assets\" FontSize=\"" + iconSize + "\"");
                xaml.AppendLine(ind + "                                   Foreground=\"" + itemFg + "\" VerticalAlignment=\"Center\"");
                xaml.AppendLine(ind + "                                   HorizontalAlignment=\"Center\"/>");
            }

            // Header text
            xaml.AppendLine(ind + "                        <TextBlock x:Name=\"HeaderText\" Grid.Column=\"2\"");
            xaml.AppendLine(ind + "                                   Text=\"{TemplateBinding Header}\"");
            xaml.AppendLine(ind + "                                   Foreground=\"" + itemFg + "\"");
            xaml.AppendLine(ind + "                                   FontSize=\"" + fontSize + "\"");
            xaml.AppendLine(ind + "                                   FontFamily=\"" + fontFamily + "\"");
            xaml.AppendLine(ind + "                                   VerticalAlignment=\"Center\"/>");

            // Shortcut text
            if (!string.IsNullOrEmpty(shortcut))
            {
                xaml.AppendLine(ind + "                        <TextBlock Grid.Column=\"3\"");
                xaml.AppendLine(ind + "                                   Text=\"" + EscapeXml(shortcut) + "\"");
                xaml.AppendLine(ind + "                                   Foreground=\"#FFFFFF5C\"");
                xaml.AppendLine(ind + "                                   FontSize=\"12\"");
                xaml.AppendLine(ind + "                                   FontFamily=\"" + fontFamily + "\"");
                xaml.AppendLine(ind + "                                   VerticalAlignment=\"Center\"");
                xaml.AppendLine(ind + "                                   Margin=\"24,0,0,0\"/>");
            }

            xaml.AppendLine(ind + "                    </Grid>");
            xaml.AppendLine(ind + "                </Border>");

            // Triggers
            xaml.AppendLine(ind + "                <ControlTemplate.Triggers>");

            // Hover
            xaml.AppendLine(ind + "                    <Trigger Property=\"IsHighlighted\" Value=\"True\">");
            xaml.AppendLine(ind + "                        <Setter TargetName=\"ItemBorder\" Property=\"Background\" Value=\"" + hoverBg + "\"/>");
            xaml.AppendLine(ind + "                    </Trigger>");

            // Pressed
            xaml.AppendLine(ind + "                    <Trigger Property=\"IsPressed\" Value=\"True\">");
            xaml.AppendLine(ind + "                        <Setter TargetName=\"ItemBorder\" Property=\"Background\" Value=\"#FFFFFF08\"/>");
            xaml.AppendLine(ind + "                        <Setter TargetName=\"HeaderText\" Property=\"Opacity\" Value=\"0.7\"/>");
            xaml.AppendLine(ind + "                    </Trigger>");

            // Disabled
            xaml.AppendLine(ind + "                    <Trigger Property=\"IsEnabled\" Value=\"False\">");
            xaml.AppendLine(ind + "                        <Setter TargetName=\"HeaderText\" Property=\"Foreground\" Value=\"#FFFFFF3D\"/>");
            xaml.AppendLine(ind + "                    </Trigger>");

            xaml.AppendLine(ind + "                </ControlTemplate.Triggers>");
            xaml.AppendLine(ind + "            </ControlTemplate>");
            xaml.AppendLine(ind + "        </MenuItem.Template>");
            xaml.AppendLine(ind + "    </MenuItem>");
        }
        else if (child.Name == "Separator")
        {
            xaml.AppendLine(ind + "    <Separator Margin=\"12,4\" Background=\"" + borderColor + "\" Height=\"1\"/>");
        }
    }

    xaml.AppendLine(ind + "</ContextMenu>");
}

// YANGI METOD: Button Template Generator
private void ConvertButtonWithTemplate(XmlNode node, StringBuilder xaml, string indentStr)
{
    string bg = GetAttribute(node, "Background", "#DDDDDD");
    string fg = GetAttribute(node, "Foreground", "#000000");
    string radius = GetAttribute(node, "CornerRadius", "0");
    string hoverColor = GetAttribute(node, "HoverColor", "");
    string pressedColor = GetAttribute(node, "PressedColor", "");
    string borderBrush = GetAttribute(node, "BorderBrush", "Transparent");
    string borderThick = GetAttribute(node, "BorderThickness", "0");
    string padding = GetAttribute(node, "Padding", "10,5");
    string content = GetAttribute(node, "Content", node.InnerText.Trim());
    string name = GetAttribute(node, "Name", "");
    string onClick = GetAttribute(node, "onClick", "");
    
    // Default hover/pressed logic if not specified
    if (string.IsNullOrEmpty(hoverColor)) 
    {
        // Simple darken logic could be here, but for now fallback to same or explicit
        hoverColor = bg; 
    }
    if (string.IsNullOrEmpty(pressedColor)) pressedColor = hoverColor;

    xaml.AppendLine(indentStr + "<Button");
    if (!string.IsNullOrEmpty(name)) xaml.AppendLine(indentStr + "    Name=\"" + name + "\"");
    
    // Add other attributes (Width, Height, Margin, etc)
    foreach (XmlAttribute attr in node.Attributes)
    {
        string n = attr.Name.ToLower();
        if (n != "background" && n != "foreground" && n != "cornerradius" && 
            n != "hovercolor" && n != "pressedcolor" && n != "borderbrush" && 
            n != "borderthickness" && n != "padding" && n != "content" && n != "name" && n != "onclick")
        {
            string xamlAttr = ConvertAttributeToXaml("Button", attr.Name, attr.Value);
            if (!string.IsNullOrEmpty(xamlAttr)) xaml.Append(indentStr + "    " + xamlAttr.Trim());
        }
    }
    xaml.AppendLine(">");

    xaml.AppendLine(indentStr + "    <Button.Template>");
    xaml.AppendLine(indentStr + "        <ControlTemplate TargetType=\"Button\">");
    xaml.AppendLine(indentStr + "            <Border x:Name=\"border\"");
    xaml.AppendLine(indentStr + "                    Background=\"" + bg + "\"");
    xaml.AppendLine(indentStr + "                    CornerRadius=\"" + radius + "\"");
    xaml.AppendLine(indentStr + "                    BorderBrush=\"" + borderBrush + "\"");
    xaml.AppendLine(indentStr + "                    BorderThickness=\"" + borderThick + "\">");
    xaml.AppendLine(indentStr + "                <ContentPresenter HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" Margin=\"" + padding + "\"/>");
    xaml.AppendLine(indentStr + "            </Border>");
    xaml.AppendLine(indentStr + "            <ControlTemplate.Triggers>");
    
    if (!string.IsNullOrEmpty(hoverColor))
    {
        xaml.AppendLine(indentStr + "                <Trigger Property=\"IsMouseOver\" Value=\"True\">");
        xaml.AppendLine(indentStr + "                    <Setter TargetName=\"border\" Property=\"Background\" Value=\"" + hoverColor + "\"/>");
        xaml.AppendLine(indentStr + "                    <Setter Property=\"Cursor\" Value=\"Hand\"/>");
        xaml.AppendLine(indentStr + "                </Trigger>");
    }
    
    if (!string.IsNullOrEmpty(pressedColor))
    {
        xaml.AppendLine(indentStr + "                <Trigger Property=\"IsPressed\" Value=\"True\">");
        xaml.AppendLine(indentStr + "                    <Setter TargetName=\"border\" Property=\"Background\" Value=\"" + pressedColor + "\"/>");
        xaml.AppendLine(indentStr + "                </Trigger>");
    }

    xaml.AppendLine(indentStr + "            </ControlTemplate.Triggers>");
    xaml.AppendLine(indentStr + "        </ControlTemplate>");
    xaml.AppendLine(indentStr + "    </Button.Template>");
    
    if (!string.IsNullOrEmpty(content))
    {
        xaml.AppendLine(indentStr + "    " + EscapeXml(content));
    }
    
    xaml.AppendLine(indentStr + "</Button>");
}
        
        private void ConvertGridDefinitions(XmlNode node, StringBuilder xaml, string indentStr, string elementName)
        {
            xaml.AppendLine(indentStr + "<" + elementName + ">");
            
            string content = node.InnerText.Trim();
            string[] parts = content.Split(',');
            
            if (elementName == "Grid.RowDefinitions")
            {
                foreach (string part in parts)
                {
                    string height = part.Trim();
                    if (!string.IsNullOrEmpty(height))
                    {
                        xaml.AppendLine(indentStr + "    <RowDefinition Height=\"" + ConvertGridLength(height) + "\" />");
                    }
                }
            }
            else
            {
                foreach (string part in parts)
                {
                    string width = part.Trim();
                    if (!string.IsNullOrEmpty(width))
                    {
                        xaml.AppendLine(indentStr + "    <ColumnDefinition Width=\"" + ConvertGridLength(width) + "\" />");
                    }
                }
            }
            
            xaml.AppendLine(indentStr + "</" + elementName + ">");
        }
        
        private string ConvertElementName(string name)
        {
            switch (name.ToLower())
            {
                // HTML elements
                case "div": return "StackPanel";
                case "span": return "TextBlock";
                case "p": return "TextBlock";
                case "h1": return "TextBlock";
                case "h2": return "TextBlock";
                case "h3": return "TextBlock";
                case "h4": return "TextBlock";
                case "h5": return "TextBlock";
                case "h6": return "TextBlock";
                case "a": return "TextBlock";
                case "label": return "Label";
                case "input": return "TextBox";
                case "textarea": return "TextBox";
                case "button": return "Button";
                case "btn": return "Button";
                case "select": return "ComboBox";
                case "option": return "ComboBoxItem";
                case "ul": return "StackPanel";
                case "ol": return "StackPanel";
                case "li": return "TextBlock";
                case "table": return "Grid";
                case "tr": return "StackPanel";
                case "td": return "TextBlock";
                case "th": return "TextBlock";
                case "img": return "Image";
                case "hr": return "Separator";
                case "br": return "Separator";
                case "form": return "StackPanel";
                case "nav": return "StackPanel";
                case "header": return "Border";
                case "footer": return "Border";
                case "section": return "StackPanel";
                case "article": return "StackPanel";
                case "aside": return "StackPanel";
                case "main": return "StackPanel";
                
                // Uvel custom elements
                case "materialbutton": return "Button";
                case "card": return "Border";
                case "box": return "Border";
                case "container": return "Border";
                case "panel": return "StackPanel";
                case "row": return "StackPanel";
                case "column": return "StackPanel";
                case "col": return "StackPanel";
                case "view": return "ContentControl";
                case "list": return "ListBox";
                case "listitem": return "ListBoxItem";
                case "dropdown": return "ComboBox";
                case "combo": return "ComboBox";
                case "check": return "CheckBox";
                case "checkbox": return "CheckBox";
                case "radio": return "RadioButton";
                case "radiobutton": return "RadioButton";
                case "progress": return "ProgressBar";
                case "progressbar": return "ProgressBar";
                case "slider": return "Slider";
                case "range": return "Slider";
                case "scroll": return "ScrollViewer";
                case "scrollview": return "ScrollViewer";
                case "wrap": return "WrapPanel";
                case "wrappanel": return "WrapPanel";
                case "dock": return "DockPanel";
                case "dockpanel": return "DockPanel";
                case "canvas": return "Canvas";
                case "uniform": return "UniformGrid";
                case "uniformgrid": return "UniformGrid";
                case "expander": return "Expander";
                case "tab": return "TabControl";
                case "tabcontrol": return "TabControl";
                case "tabitem": return "TabItem";
                case "menu": return "Menu";
                case "menuitem": return "MenuItem";
                case "toolbar": return "ToolBar";
                case "statusbar": return "StatusBar";
                case "tooltip": return "ToolTip";
                case "popup": return "Popup";
                case "groupbox": return "GroupBox";
                case "group": return "GroupBox";
                case "separator": return "Separator";
                case "passwordbox": return "PasswordBox";
                case "password": return "PasswordBox";
                case "datepicker": return "DatePicker";
                case "date": return "DatePicker";
                case "calendar": return "Calendar";
                case "richtextbox": return "RichTextBox";
                case "richtext": return "RichTextBox";
                
                default: return name;
            }
        }
        
        private string ConvertAttributeToXaml(string elementName, string attrName, string attrValue)
{
    string lowerName = attrName.ToLower();
    string xamlName = attrName;
    string xamlValue = attrValue;

    // Skip event handlers and custom Uvel attributes
    if (lowerName == "click" || lowerName == "onclick" ||
        lowerName == "mousedown" || lowerName == "onmousedown" || // <--- QO'SHILDI
    lowerName == "mouseup" || lowerName == "onmouseup" ||
        lowerName == "textchanged" || lowerName == "ontextchanged" || lowerName == "onchange" ||
        lowerName == "onenter" || lowerName == "onvaluechanged" ||
        lowerName == "onmouseenter" || lowerName == "onmouseleave" ||
        lowerName == "onload" || lowerName == "onloaded" ||
        lowerName == "onkeydown" || lowerName == "onkeyup" ||
        lowerName == "onselectionchanged" ||
        lowerName == "placeholder" || lowerName == "hint" || lowerName == "watermark" ||
        lowerName == "style" || lowerName == "class" || lowerName == "css" ||
        lowerName == "type" || lowerName == "href" || lowerName == "src" ||
        lowerName == "alt" ||
        lowerName == "data" || lowerName == "value" || lowerName == "checked" ||
        lowerName == "selected" || lowerName == "disabled" || lowerName == "readonly" ||
        lowerName == "required" || lowerName == "autofocus" || lowerName == "tabindex" ||
        lowerName == "role" || lowerName == "aria-label" || lowerName == "for" ||
        lowerName == "action" || lowerName == "method" || lowerName == "enctype" ||
        lowerName == "target" || lowerName == "rel" || lowerName == "download" ||
        lowerName == "hovercolor" || lowerName == "pressedcolor" ||
        lowerName == "focusbordercolor" || lowerName == "placeholdercolor" ||
        lowerName == "hoverbordercolor" || lowerName == "accentbottom" ||
        lowerName == "caretbrush" || lowerName == "selectionbrush" ||
        lowerName == "multiline" || lowerName == "shadow" ||
        lowerName == "disabledbackground" || lowerName == "disabledforeground" ||
        lowerName == "danger" || lowerName == "glowcolor" || lowerName == "accentcolor" ||
        lowerName == "showglow" || lowerName == "blurradius")
    {
        return "";
    }

    // CornerRadius faqat Border uchun
    if (lowerName == "cornerradius" || lowerName == "radius")
    {
        if (elementName == "Border" || elementName == "border")
        {
            return " CornerRadius=\"" + EscapeXml(attrValue) + "\"";
        }
        return "";
    }

    switch (lowerName)
    {
        case "id":
        case "name":
        case "x:name":
            xamlName = "Name";
            break;
            
        case "text":
            xamlName = "Text";
            break;
            
        case "content":
            xamlName = "Content";
            break;
            
        // ═══════════════════════════════════════════════════════════
        // RANGLARNI CONVERT QILISH (8 xonali → 6 xonali)
        // ═══════════════════════════════════════════════════════════
        case "bgcolor":
        case "background":
            xamlName = "Background";
            xamlValue = ConvertToSolidColor(attrValue);
            break;
            
        case "color":
            if (elementName == "GradientStop")
                xamlName = "Color";
            else
                xamlName = "Foreground";
            xamlValue = ConvertToSolidColor(attrValue);
            break;
            
        case "fgcolor":
        case "foreground":
            xamlName = "Foreground";
            xamlValue = ConvertToSolidColor(attrValue);
            break;
            
        case "borderbrush":
        case "bordercolor":
            if (elementName == "TextBox" || elementName == "PasswordBox")
                return "";
            xamlName = "BorderBrush";
            xamlValue = ConvertToSolidColor(attrValue);
            break;
            
        case "fontsize":
            xamlName = "FontSize";
            break;
            
        case "fontweight":
            xamlName = "FontWeight";
            break;
            
        case "fontfamily":
            xamlName = "FontFamily";
            break;
            
        case "width":
            xamlName = "Width";
            break;
            
        case "height":
            xamlName = "Height";
            break;
            
        case "margin":
            xamlName = "Margin";
            break;
            
        case "padding":
            if (elementName == "TextBox" || elementName == "PasswordBox")
                return "";
            xamlName = "Padding";
            break;
            
        case "halign":
        case "horizontalalignment":
            xamlName = "HorizontalAlignment";
            xamlValue = ConvertAlignment(attrValue);
            break;
            
        case "valign":
        case "verticalalignment":
            xamlName = "VerticalAlignment";
            xamlValue = ConvertAlignment(attrValue);
            break;
            
        case "row":
        case "grid.row":
            xamlName = "Grid.Row";
            break;
            
        case "column":
        case "col":
        case "grid.column":
            xamlName = "Grid.Column";
            break;
            
        case "rowspan":
        case "grid.rowspan":
            xamlName = "Grid.RowSpan";
            break;
            
        case "colspan":
        case "columnspan":
        case "grid.columnspan":
            xamlName = "Grid.ColumnSpan";
            break;
            
        case "borderthickness":
            if (elementName == "TextBox" || elementName == "PasswordBox")
                return "";
            xamlName = "BorderThickness";
            break;
            
        case "orientation":
            xamlName = "Orientation";
            xamlValue = ConvertOrientation(attrValue);
            break;
            
        case "wrap":
        case "textwrapping":
            xamlName = "TextWrapping";
            xamlValue = attrValue.ToLower() == "true" || attrValue.ToLower() == "wrap" ? "Wrap" : "NoWrap";
            break;
            
        case "opacity":
            xamlName = "Opacity";
            break;
            
        case "visibility":
        case "visible":
            xamlName = "Visibility";
            if (attrValue.ToLower() == "false" || attrValue.ToLower() == "hidden" || attrValue.ToLower() == "collapsed")
                xamlValue = "Collapsed";
            else
                xamlValue = "Visible";
            break;
            
        case "cursor":
            xamlName = "Cursor";
            break;
            
        case "tooltip":
            xamlName = "ToolTip";
            break;
            
        case "textalignment":
            xamlName = "TextAlignment";
            break;
            
        case "isenabled":
            xamlName = "IsEnabled";
            break;
            
        default:
            xamlName = attrName;
            break;
    }

    return " " + xamlName + "=\"" + EscapeXml(xamlValue) + "\"";
}
        
        private string ConvertAlignment(string value)
        {
            switch (value.ToLower())
            {
                case "left": return "Left";
                case "right": return "Right";
                case "center": return "Center";
                case "stretch": return "Stretch";
                case "top": return "Top";
                case "bottom": return "Bottom";
                default: return value;
            }
        }
        
        private string ConvertOrientation(string value)
        {
            return (value.ToLower() == "horizontal" || value.ToLower() == "h") ? "Horizontal" : "Vertical";
        }
        
        private string ConvertGridLength(string value)
        {
            value = value.Trim();
            if (string.IsNullOrEmpty(value) || value == "*") return "*";
            if (value.ToLower() == "auto") return "Auto";
            return value;
        }
        
        private string EscapeXml(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                       .Replace("\"", "&quot;").Replace("'", "&apos;");
        }
        
        private string GetAttribute(XmlNode node, string name, string defaultValue)
        {
            if (node == null || node.Attributes == null) return defaultValue;
            XmlAttribute attr = node.Attributes[name];
            return attr != null ? attr.Value : defaultValue;
        }
        
        private void RegisterNamedControls(Window window)
        {
            RegisterNamedControlsRecursive(window);
        }
        
        private void RegisterNamedControlsRecursive(DependencyObject parent)
        {
            if (parent == null) return;
            
            if (parent is FrameworkElement)
            {
                FrameworkElement fe = (FrameworkElement)parent;
                if (!string.IsNullOrEmpty(fe.Name))
                {
                    _engine.Controls[fe.Name] = fe;
                }
            }

            int childCount = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < childCount; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                RegisterNamedControlsRecursive(child);
            }
        }
        
        private string StableAutoName(XmlNode node, string kind)
        {
            string onClick = GetAttribute(node, "onClick", "");
            string content = GetAttribute(node, "Content", node.InnerText == null ? "" : node.InnerText.Trim());
            string seed = (kind ?? "control") + "|" + onClick + "|" + content + "|" + GetNodeIndexPath(node);
            unchecked
            {
                int hash = 23;
                for (int i = 0; i < seed.Length; i++) hash = hash * 31 + seed[i];
                if (hash < 0) hash = -hash;
                return "_uvel_" + (kind ?? "control").ToLower().Replace('.', '_') + "_" + hash.ToString("x");
            }
        }

        private string GetNodeIndexPath(XmlNode node)
        {
            try
            {
                List<int> parts = new List<int>();
                XmlNode cur = node;
                while (cur != null && cur.ParentNode != null)
                {
                    int index = 0;
                    foreach (XmlNode sibling in cur.ParentNode.ChildNodes)
                    {
                        if (sibling.NodeType == XmlNodeType.Element) index++;
                        if (object.ReferenceEquals(sibling, cur)) break;
                    }
                    parts.Insert(0, index);
                    cur = cur.ParentNode;
                }
                return string.Join("_", parts.ToArray());
            }
            catch { return "0"; }
        }

        public void WireUpEventHandlers(Window window, XmlNode uiNode)
{
    // Kichik kutish - controllar to'liq register bo'lishi uchun
    window.Dispatcher.Invoke(new Action(delegate
    {
        WireUpEventHandlersRecursive(uiNode);
    }), System.Windows.Threading.DispatcherPriority.Loaded);
}

private void WireUpEventHandlersRecursive(XmlNode node)
{
    if (node == null) return;

    foreach (XmlNode child in node.ChildNodes)
    {
        if (child.NodeType != XmlNodeType.Element) continue;
        if (child.Name.StartsWith("#")) continue;
        if (IsLogicNode(child.Name)) continue;

        string name = GetAttribute(child, "Name", "");
        if (string.IsNullOrEmpty(name)) name = GetAttribute(child, "x:Name", "");

        string onClick = GetAttribute(child, "onClick", "");
        string onMouseDown = GetAttribute(child, "onMouseDown", ""); // <--- QO'SHILDI
        if (string.IsNullOrEmpty(onMouseDown)) onMouseDown = GetAttribute(child, "MouseDown", ""); // <--- QO'SHILDI
        
        string onRightClick = GetAttribute(child, "onRightClick", "");
        string onContextMenu = GetAttribute(child, "onContextMenu", "");
        string clickable = GetAttribute(child, "Clickable", "false");

        // Auto-generated name must be deterministic and match ConvertElement / ConvertCustomButton / ConvertCustomTextBox.
        if (string.IsNullOrEmpty(name))
        {
            string normalizedForName = ConvertElementName(NormalizeUvelElementName(child.Name, child)).ToLowerInvariant();
            name = StableAutoName(child, normalizedForName == "custombutton" ? "button" : normalizedForName);
        }

        FrameworkElement control = null;
        if (!string.IsNullOrEmpty(name))
        {
            control = _engine.GetControl(name);
        }

        // Agar name yo'q lekin onClick bor, visual tree dan topishga harakat qilish
        if (control == null && !string.IsNullOrEmpty(onClick))
        {
            // FindControlByAttributes orqali topish
            control = FindControlByAttributes(child);
        }

        if (control != null)
        {
            // LEFT CLICK + Apple iOS 27 Tactile Spring Press Physics
            bool springEnabled = !GetAttribute(child, "Spring", "true").Equals("false", StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(onClick) || clickable.ToLower() == "true" || control is System.Windows.Controls.Primitives.ButtonBase)
            {
                control.Cursor = System.Windows.Input.Cursors.Hand;
                if (springEnabled)
                {
                    UvelLiquidUI.AttachSpringPress(control, 1.022, 0.962);
                }

                if (!string.IsNullOrEmpty(onClick))
                {
                    string handlerName = onClick;

                    if (control is System.Windows.Controls.Primitives.ButtonBase)
                    {
                        ((System.Windows.Controls.Primitives.ButtonBase)control).Click += delegate
                        {
                            _engine.LogClick(name, control.GetType().Name);
                            _engine.ExecuteHandler(handlerName, control);
                        };
                    }
                    else
                    {
                        control.MouseLeftButtonUp += delegate
                        {
                            _engine.LogClick(name, control.GetType().Name);
                            _engine.ExecuteHandler(handlerName, control);
                        };
                    }
                }
            }

            // RIGHT CLICK
            if (!string.IsNullOrEmpty(onRightClick) || !string.IsNullOrEmpty(onContextMenu))
            {
                string rightHandler = !string.IsNullOrEmpty(onRightClick) ? onRightClick : onContextMenu;
                control.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    _engine.ExecuteHandler(rightHandler, control);
                    e.Handled = true;
                };
            }

            // Hover Effects
            string hoverColor = GetAttribute(child, "HoverColor", "");
            if (!string.IsNullOrEmpty(hoverColor))
            {
                if (control is Control)
                {
                    Control ctrl = (Control)control;
                    Brush originalBrush = ctrl.Background;
                    Brush hoverBrush = null;
                    try { hoverBrush = (Brush)new BrushConverter().ConvertFromString(hoverColor); }
                    catch { }
                    if (hoverBrush != null)
                    {
                        ctrl.MouseEnter += delegate { ctrl.Background = hoverBrush; };
                        ctrl.MouseLeave += delegate { ctrl.Background = originalBrush; };
                    }
                }
                else if (control is Border)
                {
                    Border border = (Border)control;
                    Brush originalBrush = border.Background;
                    Brush hoverBrush = null;
                    try { hoverBrush = (Brush)new BrushConverter().ConvertFromString(hoverColor); }
                    catch { }
                    if (hoverBrush != null)
                    {
                        border.MouseEnter += delegate { border.Background = hoverBrush; };
                        border.MouseLeave += delegate { border.Background = originalBrush; };
                    }
                }
            }

            // Placeholder
            string placeholder = GetAttribute(child, "Placeholder", "");
            if (!string.IsNullOrEmpty(placeholder) && control is TextBox)
            {
                TextBox tb = (TextBox)control;
                bool hasText = !string.IsNullOrEmpty(tb.Text);

                if (!hasText)
                {
                    tb.Text = placeholder;
                    tb.Foreground = Brushes.Gray;
                }

                tb.GotFocus += delegate
                {
                    if (tb.Text == placeholder && tb.Foreground == Brushes.Gray)
                    {
                        tb.Text = "";
                        tb.Foreground = Brushes.White;
                    }
                };

                tb.LostFocus += delegate
                {
                    if (string.IsNullOrWhiteSpace(tb.Text))
                    {
                        tb.Text = placeholder;
                        tb.Foreground = Brushes.Gray;
                    }
                };
            }

            // TextChanged
            string onTextChanged = GetAttribute(child, "onChange", "");
            if (string.IsNullOrEmpty(onTextChanged))
                onTextChanged = GetAttribute(child, "onTextChanged", "");
            if (!string.IsNullOrEmpty(onTextChanged) && control is TextBox)
            {
                string handler = onTextChanged;
                ((TextBox)control).TextChanged += delegate
                {
                    _engine.ExecuteHandler(handler, control);
                };
            }

            // ValueChanged
            string onValueChanged = GetAttribute(child, "onValueChanged", "");
            if (!string.IsNullOrEmpty(onValueChanged) && control is System.Windows.Controls.Primitives.RangeBase)
            {
                string handler = onValueChanged;
                ((System.Windows.Controls.Primitives.RangeBase)control).ValueChanged += delegate
                {
                    _engine.ExecuteHandler(handler, control);
                };
            }

            // Enter key on TextBox / PasswordBox / any control
            string onEnter = GetAttribute(child, "onEnter", GetAttribute(child, "onSubmit", ""));
            if (!string.IsNullOrEmpty(onEnter))
            {
                string enterHandler = onEnter;
                control.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter || e.Key == Key.Return)
                    {
                        if (control is TextBox)
                            _engine.SetVariable("_inputText", ((TextBox)control).Text);
                        _engine.ExecuteHandler(enterHandler, control);
                        e.Handled = true;
                    }
                };
            }

            // KeyDown / KeyUp
            string onKeyDown = GetAttribute(child, "onKeyDown", "");
            if (!string.IsNullOrEmpty(onKeyDown))
            {
                string kdHandler = onKeyDown;
                control.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    _engine.SetVariable("_lastKey", e.Key.ToString());
                    _engine.ExecuteHandler(kdHandler, control);
                };
            }

            // Double click
            string onDoubleClick = GetAttribute(child, "onDoubleClick", "");
            if (!string.IsNullOrEmpty(onDoubleClick))
            {
                string dcHandler = onDoubleClick;
                if (control is Control)
                {
                    ((Control)control).MouseDoubleClick += delegate
                    {
                        _engine.ExecuteHandler(dcHandler, control);
                    };
                }
                else
                {
                    control.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                    {
                        if (e.ClickCount == 2)
                        {
                            _engine.ExecuteHandler(dcHandler, control);
                            e.Handled = true;
                        }
                    };
                }
            }

            // SelectionChanged (ComboBox, ListBox, Selector)
            string onSelectionChanged = GetAttribute(child, "onSelectionChanged", GetAttribute(child, "onSelect", ""));
            if (!string.IsNullOrEmpty(onSelectionChanged) && control is System.Windows.Controls.Primitives.Selector)
            {
                string selHandler = onSelectionChanged;
                System.Windows.Controls.Primitives.Selector selector = (System.Windows.Controls.Primitives.Selector)control;
                selector.SelectionChanged += delegate
                {
                    _engine.SetVariable("_selectedIndex", selector.SelectedIndex);
                    if (selector.SelectedItem != null)
                        _engine.SetVariable("_selectedValue", selector.SelectedItem.ToString());
                    _engine.ExecuteHandler(selHandler, control);
                };
            }
        }

        WireUpEventHandlersRecursive(child);
    }
}

// YANGI helper metod
private FrameworkElement FindControlByAttributes(XmlNode node)
{
    return null;
}

private bool IsLogicNode(string name)
{
    return name == "Logic" || name == "Handler" || name == "Var" || name == "Variable" ||
           name == "Styles" || name == "Style" || name == "Shortcuts" || name == "KeyBinding" ||
           name == "Bindings" || name == "Bind" || name == "Timer";
}
        public void WireUpShortcuts(Window window, XmlNode shortcutsNode)
        {
            if (shortcutsNode == null) return;

            window.PreviewKeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                Key actualKey = (e.Key == Key.System) ? e.SystemKey : e.Key;
                bool typingInInput = Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is PasswordBox || Keyboard.FocusedElement is RichTextBox;

                foreach (XmlNode child in shortcutsNode.ChildNodes)
                {
                    if (child.NodeType != XmlNodeType.Element) continue;
                    
                    if (child.Name == "KeyBinding")
                    {
                        string keyStr = GetAttribute(child, "Key", "");
                        string modStr = GetAttribute(child, "Modifiers", GetAttribute(child, "Modifier", ""));
                        string handler = GetAttribute(child, "Handler", GetAttribute(child, "Action", ""));
                        bool allowInTextBox = GetAttribute(child, "AllowInInput", "false").Equals("true", StringComparison.OrdinalIgnoreCase);

                        if (string.IsNullOrEmpty(keyStr) || string.IsNullOrEmpty(handler))
                            continue;

                        // Parse combined form like "Ctrl+R" or "Alt+Left"
                        if (keyStr.Contains("+") && string.IsNullOrEmpty(modStr))
                        {
                            int lastPlus = keyStr.LastIndexOf('+');
                            modStr = keyStr.Substring(0, lastPlus);
                            keyStr = keyStr.Substring(lastPlus + 1);
                        }

                        ModifierKeys requiredMods = ParseModifierKeys(modStr);
                        if (Keyboard.Modifiers != requiredMods)
                            continue;

                        // Plain single-key shortcuts (like Space / Delete / Backspace) shouldn't hijack active TextBox typing unless AllowInInput="true"
                        if (typingInInput && requiredMods == ModifierKeys.None && !allowInTextBox &&
                            actualKey != Key.Escape && (actualKey < Key.F1 || actualKey > Key.F12))
                        {
                            continue;
                        }

                        Key targetKey;
                        if (TryParseShortcutKey(keyStr, out targetKey) && actualKey == targetKey)
                        {
                            _engine.ExecuteHandler(handler, s);
                            e.Handled = true;
                            break;
                        }
                    }
                }
            };
        }

        private static ModifierKeys ParseModifierKeys(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return ModifierKeys.None;
            ModifierKeys mods = ModifierKeys.None;
            string[] parts = raw.Split(new char[] { '+', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string part in parts)
            {
                switch (part.Trim().ToLowerInvariant())
                {
                    case "ctrl":
                    case "control":
                        mods |= ModifierKeys.Control;
                        break;
                    case "alt":
                        mods |= ModifierKeys.Alt;
                        break;
                    case "shift":
                        mods |= ModifierKeys.Shift;
                        break;
                    case "win":
                    case "windows":
                    case "meta":
                        mods |= ModifierKeys.Windows;
                        break;
                }
            }
            return mods;
        }

        private static bool TryParseShortcutKey(string raw, out Key key)
        {
            key = Key.None;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string k = raw.Trim();
            switch (k.ToLowerInvariant())
            {
                case "del": key = Key.Delete; return true;
                case "esc": key = Key.Escape; return true;
                case "enter": key = Key.Return; return true;
                case "spacebar": key = Key.Space; return true;
                case "plus":
                case "=": key = Key.OemPlus; return true;
                case "minus":
                case "-": key = Key.OemMinus; return true;
            }
            if (k.Length == 1 && char.IsDigit(k[0]))
            {
                k = "D" + k;
            }
            return Enum.TryParse(k, true, out key);
        }
    }
    
    public class StyleDefinition
    {
        public string Name { get; set; }
        public string TargetType { get; set; }
        public Dictionary<string, string> Properties { get; set; }
    }
}
