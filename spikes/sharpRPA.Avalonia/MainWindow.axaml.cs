using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using sharpRPA.Core;
using sharpRPA.Core.Services;

namespace sharpRPA.Avalonia
{
    public partial class MainWindow : Window
    {
        private ScriptCatalog catalog;
        private ScriptRunManager runs;
        private readonly List<ScriptSummary> scripts = new List<ScriptSummary>();
        private string currentRunId;
        private int loggedLines;
        private readonly DispatcherTimer pollTimer;

        public MainWindow() : this(null)
        {
        }

        public MainWindow(string initialDir)
        {
            InitializeComponent();

            runs = new ScriptRunManager();
            pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            pollTimer.Tick += OnPollTick;

            DirBox.Text = initialDir ?? Common.GetScriptFolderPath();
            RefreshBtn.Click += OnRefresh;
            ScriptList.SelectionChanged += OnSelectionChanged;
            ValidateBtn.Click += OnValidate;
            RunBtn.Click += OnRun;
            CancelBtn.Click += OnCancel;

            RefreshScripts();
        }

        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
            DirBox = this.FindControl<TextBox>("DirBox");
            RefreshBtn = this.FindControl<Button>("RefreshBtn");
            ValidateBtn = this.FindControl<Button>("ValidateBtn");
            RunBtn = this.FindControl<Button>("RunBtn");
            CancelBtn = this.FindControl<Button>("CancelBtn");
            StatusText = this.FindControl<TextBlock>("StatusText");
            ScriptList = this.FindControl<ListBox>("ScriptList");
            CommandList = this.FindControl<ListBox>("CommandList");
            LogBox = this.FindControl<TextBox>("LogBox");
            DirStatus = this.FindControl<TextBlock>("DirStatus");
        }

        private void RefreshScripts()
        {
            var dir = DirBox.Text == null ? string.Empty : DirBox.Text.Trim();
            scripts.Clear();

            try
            {
                catalog = new ScriptCatalog(dir.Length == 0 ? null : dir);
                scripts.AddRange(catalog.ListScripts());
                DirStatus.Text = "目录: " + catalog.ScriptDirectory + "  (" + scripts.Count + " 个脚本)";
            }
            catch (Exception ex)
            {
                catalog = null;
                DirStatus.Text = "目录无效: " + ex.Message;
            }

            ScriptList.ItemsSource = null;
            ScriptList.ItemsSource = scripts;
            CommandList.ItemsSource = null;
        }

        private void OnRefresh(object sender, RoutedEventArgs e)
        {
            RefreshScripts();
            AppendLog("--- 列表已刷新 ---");
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (catalog == null || !(ScriptList.SelectedItem is ScriptSummary selected))
            {
                CommandList.ItemsSource = null;
                return;
            }

            try
            {
                var detail = catalog.GetScript(selected.Path);
                CommandList.ItemsSource = detail.Commands
                    .Select(c => new string(' ', c.Depth * 2) + c.LineNumber + ". [" + c.CommandType + "] " + c.DisplayValue)
                    .ToList();
            }
            catch (Exception ex)
            {
                CommandList.ItemsSource = new[] { "无法加载: " + ex.Message };
            }
        }

        private void OnValidate(object sender, RoutedEventArgs e)
        {
            if (catalog == null || !(ScriptList.SelectedItem is ScriptSummary selected))
            {
                AppendLog("请先选择脚本");
                return;
            }

            var result = catalog.ValidateScript(selected.Path);
            if (result.IsValid)
            {
                AppendLog("校验通过: " + selected.Name);
            }
            else
            {
                foreach (var error in result.Errors)
                {
                    AppendLog("校验错误: " + error);
                }
            }
        }

        private void OnRun(object sender, RoutedEventArgs e)
        {
            if (catalog == null || !(ScriptList.SelectedItem is ScriptSummary selected))
            {
                AppendLog("请先选择脚本");
                return;
            }

            try
            {
                var info = runs.Start(selected.Path, timeoutSeconds: 120);
                currentRunId = info.Id;
                loggedLines = 0;
                RunBtn.IsEnabled = false;
                CancelBtn.IsEnabled = true;
                StatusText.Text = "运行中…";
                AppendLog("=== 开始运行 " + selected.Name + " (run " + info.Id + ") ===");
                pollTimer.Start();
            }
            catch (Exception ex)
            {
                AppendLog("启动失败: " + ex.Message);
            }
        }

        private void OnCancel(object sender, RoutedEventArgs e)
        {
            if (currentRunId != null && runs.Cancel(currentRunId))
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
            StatusText.Text = info.Status + (info.CurrentLineNumber.HasValue ? "  行 " + info.CurrentLineNumber : string.Empty);

            if (info.Status != "Running")
            {
                pollTimer.Stop();
                FinishRun(info.Status + (string.IsNullOrEmpty(info.Error) ? string.Empty : " — " + info.Error));
            }
        }

        private void FinishRun(string summary)
        {
            AppendLog("=== 结束: " + summary + " ===");
            currentRunId = null;
            RunBtn.IsEnabled = true;
            CancelBtn.IsEnabled = false;
            StatusText.Text = summary;
        }

        private void AppendLog(string line)
        {
            LogBox.Text = string.IsNullOrEmpty(LogBox.Text)
                ? line
                : LogBox.Text + Environment.NewLine + line;
            LogBox.CaretIndex = LogBox.Text.Length;
        }
    }
}
