using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using sharpRPA.Core;
using sharpRPA.Core.Services;

namespace sharpRPA.Avalonia
{
    public partial class MainWindow : Window
    {
        private const string AllGroups = "全部分组";
        private const string RunningStatus = "running";

        private readonly CommandCatalog commandCatalog = new CommandCatalog();
        private readonly List<ScriptEntry> scripts = new List<ScriptEntry>();
        private readonly List<CatalogEntry> catalogEntries = new List<CatalogEntry>();
        private readonly DispatcherTimer pollTimer;

        private ScriptCatalog catalog;
        private ScriptRunManager runs;
        private string currentRunId;
        private int loggedLines;
        private DateTimeOffset? runStartedAt;

        public MainWindow() : this(null)
        {
        }

        public MainWindow(string initialDir)
        {
            InitializeComponent();

            runs = new ScriptRunManager();
            pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            pollTimer.Tick += OnPollTick;

            DirBox.Text = initialDir ?? Common.GetScriptFolderPath();
            RefreshBtn.Click += OnRefresh;
            BrowseBtn.Click += OnBrowse;
            ScriptList.SelectionChanged += OnScriptSelected;
            ValidateBtn.Click += OnValidate;
            RunBtn.Click += OnRun;
            CancelBtn.Click += OnCancel;
            GroupList.SelectionChanged += OnGroupSelected;
            CatalogList.SelectionChanged += OnCatalogSelected;

            LoadCommandGroups();
            RefreshScripts();
        }

        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
            DirBox = this.FindControl<TextBox>("DirBox");
            BrowseBtn = this.FindControl<Button>("BrowseBtn");
            RefreshBtn = this.FindControl<Button>("RefreshBtn");
            ValidateBtn = this.FindControl<Button>("ValidateBtn");
            RunBtn = this.FindControl<Button>("RunBtn");
            CancelBtn = this.FindControl<Button>("CancelBtn");
            StatusText = this.FindControl<TextBlock>("StatusText");
            ScriptList = this.FindControl<ListBox>("ScriptList");
            VariableList = this.FindControl<ListBox>("VariableList");
            CommandList = this.FindControl<ListBox>("CommandList");
            LogBox = this.FindControl<TextBox>("LogBox");
            GroupList = this.FindControl<ListBox>("GroupList");
            CatalogList = this.FindControl<ListBox>("CatalogList");
            CatalogDetail = this.FindControl<TextBox>("CatalogDetail");
            DirStatus = this.FindControl<TextBlock>("DirStatus");
        }

        protected override void OnClosed(EventArgs e)
        {
            pollTimer.Stop();
            base.OnClosed(e);
        }

        private async void OnBrowse(object sender, RoutedEventArgs e)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "选择脚本目录",
                AllowMultiple = false
            });

            if (folders.Count == 0)
            {
                return;
            }

            var folder = folders[0];
            DirBox.Text = folder.TryGetLocalPath() ?? folder.Path.LocalPath;
            RefreshScripts();
        }

        private void RefreshScripts()
        {
            var dir = DirBox.Text == null ? string.Empty : DirBox.Text.Trim();
            scripts.Clear();

            try
            {
                catalog = new ScriptCatalog(dir.Length == 0 ? null : dir);
                scripts.AddRange(catalog.ListScripts().Select(summary => new ScriptEntry(summary)));
                DirStatus.Text = "目录: " + catalog.ScriptDirectory + "  (" + scripts.Count + " 个脚本)";
            }
            catch (Exception ex)
            {
                catalog = null;
                DirStatus.Text = "目录无效: " + ex.Message;
            }

            ScriptList.ItemsSource = null;
            ScriptList.ItemsSource = scripts;
            VariableList.ItemsSource = null;
            CommandList.ItemsSource = null;
        }

        private void OnRefresh(object sender, RoutedEventArgs e)
        {
            RefreshScripts();
            AppendLog("--- 列表已刷新 ---");
        }

        private void OnScriptSelected(object sender, SelectionChangedEventArgs e)
        {
            if ((catalog == null) || !(ScriptList.SelectedItem is ScriptEntry selected))
            {
                VariableList.ItemsSource = null;
                CommandList.ItemsSource = null;
                return;
            }

            try
            {
                var detail = catalog.GetScript(selected.Summary.Path);

                VariableList.ItemsSource = detail.Variables
                    .Select(variable => variable.Name + " = " + variable.Value)
                    .ToList();

                CommandList.ItemsSource = detail.Commands
                    .Select(command =>
                        new string(' ', command.Depth * 2)
                        + command.LineNumber + ". "
                        + (command.IsCommented ? "[注释] " : string.Empty)
                        + "[" + command.CommandType + "] "
                        + command.DisplayValue)
                    .ToList();
            }
            catch (Exception ex)
            {
                VariableList.ItemsSource = null;
                CommandList.ItemsSource = new[] { "无法加载: " + ex.Message };
            }
        }

        private void OnValidate(object sender, RoutedEventArgs e)
        {
            if ((catalog == null) || !(ScriptList.SelectedItem is ScriptEntry selected))
            {
                AppendLog("请先选择脚本");
                return;
            }

            var result = catalog.ValidateScript(selected.Summary.Path);
            if (result.IsValid)
            {
                AppendLog("校验通过: " + selected.Summary.Name);
            }
            else
            {
                foreach (var error in result.Errors)
                {
                    AppendLog("校验错误: " + error);
                }
            }

            foreach (var warning in result.Warnings)
            {
                AppendLog("校验警告: " + warning);
            }
        }

        private void OnRun(object sender, RoutedEventArgs e)
        {
            if ((catalog == null) || !(ScriptList.SelectedItem is ScriptEntry selected))
            {
                AppendLog("请先选择脚本");
                return;
            }

            try
            {
                var info = runs.Start(selected.Summary.Path, timeoutSeconds: 120);
                currentRunId = info.Id;
                loggedLines = 0;
                runStartedAt = info.StartedAt;
                RunBtn.IsEnabled = false;
                CancelBtn.IsEnabled = true;
                StatusText.Text = "运行中…";
                AppendLog("=== 开始运行 " + selected.Summary.Name + " (run " + info.Id + ") ===");
                pollTimer.Start();
            }
            catch (Exception ex)
            {
                AppendLog("启动失败: " + ex.Message);
            }
        }

        private void OnCancel(object sender, RoutedEventArgs e)
        {
            if ((currentRunId != null) && runs.Cancel(currentRunId))
            {
                AppendLog("已请求取消…");
            }
        }

        private void OnPollTick(object sender, EventArgs e)
        {
            if (currentRunId == null)
            {
                pollTimer.Stop();
                return;
            }

            var info = runs.Get(currentRunId);
            if (info == null)
            {
                pollTimer.Stop();
                FinishRun("运行记录已丢失");
                return;
            }

            for (var i = loggedLines; i < info.Log.Count; i++)
            {
                AppendLog(info.Log[i]);
            }

            loggedLines = info.Log.Count;

            StatusText.Text = info.Status
                + (info.CurrentLineNumber.HasValue ? "  行 " + info.CurrentLineNumber : string.Empty)
                + (runStartedAt.HasValue ? "  " + (DateTimeOffset.Now - runStartedAt.Value).TotalSeconds.ToString("0.0") + "s" : string.Empty);

            if (!IsRunning(info.Status))
            {
                pollTimer.Stop();
                FinishRun(info.Status + (string.IsNullOrEmpty(info.Error) ? string.Empty : " — " + info.Error));
            }
        }

        private void FinishRun(string summary)
        {
            AppendLog("=== 结束: " + summary + " ===");
            currentRunId = null;
            runStartedAt = null;
            RunBtn.IsEnabled = true;
            CancelBtn.IsEnabled = false;
            StatusText.Text = summary;
        }

        private static bool IsRunning(string status)
        {
            return string.Equals(status, RunningStatus, StringComparison.OrdinalIgnoreCase);
        }

        private void AppendLog(string line)
        {
            LogBox.Text = string.IsNullOrEmpty(LogBox.Text)
                ? line
                : LogBox.Text + Environment.NewLine + line;
            LogBox.CaretIndex = LogBox.Text.Length;
        }

        private void LoadCommandGroups()
        {
            var groups = commandCatalog.ListSummaries()
                .Select(command => command.Group)
                .Where(group => !string.IsNullOrEmpty(group))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(group => group, StringComparer.Ordinal)
                .ToList();

            groups.Insert(0, AllGroups);

            GroupList.ItemsSource = groups;
            GroupList.SelectedIndex = 0;
        }

        private void OnGroupSelected(object sender, SelectionChangedEventArgs e)
        {
            var group = GroupList.SelectedItem as string;
            if (group == null)
            {
                return;
            }

            catalogEntries.Clear();
            catalogEntries.AddRange(commandCatalog.ListSummaries()
                .Where(command => group == AllGroups || string.Equals(command.Group, group, StringComparison.Ordinal))
                .OrderBy(command => command.SelectionName, StringComparer.Ordinal)
                .Select(command => new CatalogEntry(command)));

            CatalogList.ItemsSource = null;
            CatalogList.ItemsSource = catalogEntries;
            CatalogDetail.Text = string.Empty;
        }

        private void OnCatalogSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!(CatalogList.SelectedItem is CatalogEntry entry))
            {
                CatalogDetail.Text = string.Empty;
                return;
            }

            var info = commandCatalog.Describe(entry.Summary.TypeName);
            if (info == null)
            {
                CatalogDetail.Text = entry.Summary.TypeName + Environment.NewLine + Environment.NewLine + entry.Summary.Description;
                return;
            }

            var text = new StringBuilder();
            text.AppendLine(info.SelectionName + "  [" + info.TypeName + "]");
            text.AppendLine("分组: " + info.Group);
            text.AppendLine();
            text.AppendLine(info.Description);
            text.AppendLine();

            if (!string.IsNullOrEmpty(info.Implementation))
            {
                text.AppendLine("实现: " + info.Implementation);
                text.AppendLine();
            }

            if (info.Properties.Count == 0)
            {
                text.AppendLine("（无参数）");
            }
            else
            {
                text.AppendLine("参数:");
                foreach (var property in info.Properties)
                {
                    text.AppendLine("  - " + property.Name + " : " + property.Type
                        + (property.Options.Count > 0 ? "  [" + string.Join(" | ", property.Options) + "]" : string.Empty)
                        + (property.SupportsVariables ? "  (支持变量)" : string.Empty));
                    if (!string.IsNullOrEmpty(property.Description))
                    {
                        text.AppendLine("      " + property.Description);
                    }
                }
            }

            CatalogDetail.Text = text.ToString();
        }

        private sealed class ScriptEntry
        {
            public ScriptEntry(ScriptSummary summary)
            {
                Summary = summary;
            }

            public ScriptSummary Summary { get; private set; }

            public override string ToString()
            {
                return Summary.Name;
            }
        }

        private sealed class CatalogEntry
        {
            public CatalogEntry(CommandSummary summary)
            {
                Summary = summary;
            }

            public CommandSummary Summary { get; private set; }

            public override string ToString()
            {
                return Summary.SelectionName;
            }
        }
    }
}
