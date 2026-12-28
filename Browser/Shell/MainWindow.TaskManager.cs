using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Task manager (0.14.18): ">tasks" or page menu. One row per process; tabs that share a renderer share a row.
// The timer only runs while the window is open.
public partial class MainWindow
{
    private Window? _taskWindow;

    private void OpenTaskManager()
    {
        if (_taskWindow != null) { _taskWindow.Activate(); return; }
        var (bg, fg, _, _) = DialogColors();
        var rows = new StackPanel { Margin = new Thickness(12) };
        var win = new Window
        {
            Title = "Task manager", Owner = this, Background = bg, Width = 560, Height = 420,
            Content = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var last = new Dictionary<int, (TimeSpan Cpu, DateTime At)>();
        bool busy = false;

        async Task Refresh()
        {
            if (busy) return;
            busy = true;
            try
            {
                var tabs = AllTabsForEngine().Where(t => t.View.CoreWebView2 != null).ToList();
                var found = new List<(int Id, string Name, bool CanEnd)> { (Environment.ProcessId, "Lemnis window", false) };
                foreach (var env in tabs.Select(t => t.View.CoreWebView2.Environment).Distinct())
                    foreach (var info in await env.GetProcessExtendedInfosAsync())
                    {
                        var titles = new List<string>();
                        foreach (var frame in info.AssociatedFrameInfos)
                        {
                            var top = frame;
                            while (top.ParentFrameInfo != null) top = top.ParentFrameInfo;
                            var tab = tabs.FirstOrDefault(t => t.View.CoreWebView2.FrameId == top.FrameId);
                            if (tab != null && !titles.Contains(tab.Title)) titles.Add(tab.Title);
                        }
                        var kind = info.ProcessInfo.Kind;
                        string name = titles.Count > 0 ? string.Join(" + ", titles) : kind.ToString();
                        found.Add((info.ProcessInfo.ProcessId, name, kind == CoreWebView2ProcessKind.Renderer));
                    }

                rows.Children.Clear();
                foreach (var item in found.DistinctBy(f => f.Id))
                {
                    try
                    {
                        using var p = Process.GetProcessById(item.Id);
                        var now = DateTime.UtcNow;
                        var cpu = p.TotalProcessorTime;
                        string load = last.TryGetValue(item.Id, out var prev)
                            ? $"{(cpu - prev.Cpu).TotalMilliseconds / (now - prev.At).TotalMilliseconds / Environment.ProcessorCount * 100:0.0}%"
                            : "…";
                        last[item.Id] = (cpu, now);

                        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                        var end = MakeDialogButton("End");
                        end.Visibility = item.CanEnd ? Visibility.Visible : Visibility.Hidden;
                        int id = item.Id;
                        end.Click += (_, _) =>
                        {
                            try { using var victim = Process.GetProcessById(id); victim.Kill(); }
                            catch { ShowToast("Could not end that process"); }
                        };
                        DockPanel.SetDock(end, Dock.Right);
                        row.Children.Add(end);
                        var stats = new TextBlock { Text = $"CPU {load}    {p.WorkingSet64 / 1048576} MB", Foreground = fg, Width = 150, VerticalAlignment = VerticalAlignment.Center };
                        DockPanel.SetDock(stats, Dock.Right);
                        row.Children.Add(stats);
                        row.Children.Add(new TextBlock { Text = item.Name, ToolTip = item.Name, Foreground = fg, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                        rows.Children.Add(row);
                    }
                    catch { /* the process ended between listing and reading it */ }
                }
            }
            catch (Exception ex)
            {
                rows.Children.Clear();
                rows.Children.Add(new TextBlock { Text = "Could not read processes: " + ex.Message, Foreground = fg, TextWrapping = TextWrapping.Wrap });
            }
            finally { busy = false; }
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += async (_, _) => await Refresh();
        win.Closed += (_, _) => { timer.Stop(); _taskWindow = null; };
        _taskWindow = win;
        win.Show();
        timer.Start();
        _ = Refresh();
    }
}
