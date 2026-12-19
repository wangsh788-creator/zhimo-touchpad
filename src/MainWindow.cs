using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ZhiMo
{
    internal partial class MainWindow : Window
    {
        private const int MaxChoices = 6, ConfirmCommand = 6, CopyCommand = 7;
        private readonly InkPage page = new InkPage();
        private readonly StrokeCursor cursor;
        private readonly RecognitionWorker recognition;
        private readonly DispatcherTimer debounce = new DispatcherTimer();
        private readonly DispatcherTimer idle = new DispatcherTimer();
        private readonly bool testing;
        private List<PadDevice> pads = new List<PadDevice>();
        private Forms.NotifyIcon tray;
        private Forms.ContextMenuStrip menu;
        private System.Drawing.Icon icon;
        private IntPtr hwnd;
        private HwndSource source;
        private string hotkey, engine;
        private bool initialized, checkedInk, cleaned, writing, direct, sending, pending, wasPractice;
        private bool mouseStroke, confirmOnRelease;
        private Key choiceOnRelease;
        private int choiceRevision;
        private bool blockTouch, armWhenActive;
        private Target target;
        private string[] options = Array.Empty<string>();
        private string buffer = "";
        private int offset, queued = -1;
        private string message;
        private Desktop.Position startPointer;
        private bool restorePointer;
        private readonly Button[] choices = new Button[MaxChoices];

        internal MainWindow(bool test = false)
        {
            testing = test;
            InitializeComponent();
            Fit.MaxHeight = Math.Max(280, SystemParameters.WorkArea.Height - 8);
            Fit.MaxWidth = SystemParameters.WorkArea.Width;
            Board.Page = page;
            cursor = new StrokeCursor(EndContact);
            CreateButtons();
            RefreshPads();
            page.Changed += OnPageChanged;
            page.Lifted += OnLift;
            advance.Tick += AdvanceTick;
            pickTimer.Tick += WatchPick;
            PreviewMouseLeftButtonDown += (_, __) => { if (writing && advance.IsEnabled) StopCountdown(); };
            debounce.Interval = TimeSpan.FromMilliseconds(80);
            debounce.Tick += (_, __) => Recognize();
            idle.Interval = TimeSpan.FromSeconds(45);
            idle.Tick += (_, __) => {
                idle.Stop();
                if (direct) { SetDirect(false); Notice("已暂停触控板直写，按 Tab 继续。"); }
            };
            recognition = new RecognitionWorker(Dispatcher, OnEngine, OnCandidates);
            SourceInitialized += (_, __) => InitializeHandle();
            Activated += (_, __) =>
            {
                if (!writing || sending || Choosing) return;
                Focus();
                // Activation may be delivered after Show() returns on a busy desktop.
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (armWhenActive && IsActive && writing && !sending && !cleaned)
                    {
                        message = null;
                        SetDirect(true);
                    }
                }));
            };
            Deactivated += (_, __) => PauseOnBlur();
            Closing += (_, __) => Cleanup();
            LocationChanged += (_, __) => { if (direct && cursor.Held) { cursor.Release(); EndContact(); } };
            RenderHome();
        }

        internal void StartInTray()
        {
            // A hidden WPF Window has no HWND until this point. Register the hotkey
            // and create the notification icon before the first call to Show().
            new WindowInteropHelper(this).EnsureHandle();
            if (tray != null && hotkey != Desktop.DefaultHotkey)
                tray.ShowBalloonTip(6000, "指墨", hotkey == null ?
                    "快捷键被占用。点击托盘图标打开指墨。" : "默认快捷键被占用，请改按 " + hotkey + "。",
                    Forms.ToolTipIcon.Info);
        }

        private void InitializeHandle()
        {
            hwnd = new WindowInteropHelper(this).Handle;
            source = HwndSource.FromHwnd(hwnd);
            source.AddHook(WndProc);
            initialized = true;
            if (testing)
                hotkey = Desktop.DefaultHotkey;
            else
            {
                hotkey = Desktop.Bind(hwnd);
                RefreshLogin();
                icon = System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath);
                menu = new Forms.ContextMenuStrip();
                menu.Items.Add("打开指墨", null, (_, __) => Restore());
                menu.Items.Add("退出程序", null, (_, __) => Close());
                tray = new Forms.NotifyIcon {
                    Icon = icon, Text = "指墨 · " + (hotkey ?? "触控板手写"), ContextMenuStrip = menu, Visible = true
                };
                tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Restore(); };
            }
            RenderHome();
        }

        private void RefreshLogin()
        {
            try
            {
                RunOnLogin.IsChecked = LoginStartup.IsEnabled();
                RunOnLogin.IsEnabled = true;
                RunOnLogin.ToolTip = "登录 Windows 后在托盘待命，不弹出主窗口";
            }
            catch (Exception ex)
            {
                RunOnLogin.IsChecked = false;
                RunOnLogin.IsEnabled = false;
                ToolTipService.SetShowOnDisabled(RunOnLogin, true);
                RunOnLogin.ToolTip = ex.Message;
            }
        }

        private void ToggleLogin(object sender, RoutedEventArgs e)
        {
            if (testing) { RunOnLogin.IsChecked = false; return; }
            try { LoginStartup.SetEnabled(RunOnLogin.IsChecked == true); }
            catch (Exception ex)
            {
                RefreshLogin();
                MessageBox.Show(this, "无法修改登录启动设置。\n" + ex.Message, "指墨",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void RefreshPads()
        {
            try { pads = PadDevice.Discover(); }
            catch { pads = new List<PadDevice>(); }
            Board.Aspect = pads.Count > 0 ? pads[0].Aspect : 12.0/7;
        }

        private IntPtr WndProc(IntPtr window, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (cleaned) return IntPtr.Zero;
            if (msg == 0x0312 && wParam.ToInt32() == Desktop.HotkeyId)
            {
                handled = true;
                if (!sending) ToggleWriting();
            }
            else if (msg == Desktop.ShowHome && msg != 0)
            {
                handled = true;
                if (!sending) Restore();
            }
            else if (msg == 0x00FF && direct && writing && !sending &&
                Desktop.GetForegroundWindow() == hwnd)
            {
                try { ProcessPacket(PadDevice.ReadInput(lParam)); }
                catch (Exception) { SetDirect(false); Notice("无法读取触控板，已切到鼠标拖写。"); }
                // DefWindowProc must still release foreground WM_INPUT resources.
            }
            return IntPtr.Zero;
        }

        internal void ProcessPacket(byte[] bytes)
        {
            if (!direct || !writing || sending || !IsActive || Choosing) return;
            PadDevice.Dispatch(pads, bytes, contact =>
            {
                if (!direct || blockTouch || !IsActive) return;
                if (!cursor.Guard(Board, contact))
                {
                    SetDirect(false); Notice("光标保护不可用，已切到鼠标拖写。"); return;
                }
                idle.Stop(); idle.Start();
                page.Feed(contact);
            });
        }

        private void ToggleWriting()
        {
            if (Choosing)
            {
                if (IsActive) { CancelTargetPick(null, null); return; }
                EndPick();
            }
            if (writing && IsActive) { CancelSession(); return; }
            OpenFor(Target.Capture(hwnd), false);
        }

        private void Restore()
        {
            if (sending || cleaned) return;
            if (Choosing) EndPick();
            if (!writing) { if (!testing) RefreshLogin(); RefreshPads(); RenderHome(); }
            BringForward();
        }

        private void BringForward()
        {
            if (!IsVisible) Show();
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            Activate();
            if (!IsActive && !testing) Desktop.SetForegroundWindow(hwnd);
            Focus();
        }

        private void CenterOn(IntPtr reference, Desktop.Position? anchor = null)
        {
            UpdateLayout();
            var screen = anchor.HasValue ? Forms.Screen.FromPoint(new System.Drawing.Point(anchor.Value.X, anchor.Value.Y)) :
                Forms.Screen.FromHandle(reference == IntPtr.Zero ? hwnd : reference);
            var area = screen.WorkingArea;
            double scale = VisualScale();
            Fit.MaxWidth = area.Width/scale;
            Fit.MaxHeight = area.Height/scale - 4;
            UpdateLayout();
            int width = (int)Math.Ceiling(ActualWidth*scale), height = (int)Math.Ceiling(ActualHeight*scale);
            var where = anchor.HasValue ? Beside(area, width, height, anchor.Value, (int)(24*scale)) :
                new Desktop.Position { X = area.Left + Math.Max(0, (area.Width - width)/2),
                    Y = area.Top + Math.Max(0, (area.Height - height)/2) };
            Desktop.SetWindowPos(hwnd, IntPtr.Zero, where.X, where.Y, 0, 0, 0x15);
        }

        internal void StartSession(Target destination, bool practice)
        {
            if (sending || cleaned) return;
            if (!initialized) new WindowInteropHelper(this).EnsureHandle();
            StopInput();
            RefreshPads();
            writing = true;
            message = null;
            previousInk = null;
            buffer = "";
            Connect(destination, practice);
            page.Clear();
            Home.Visibility = Visibility.Collapsed;
            Writer.Visibility = HomeButton.Visibility = Visibility.Visible;
            BringForward();
            CenterOn(destination?.Window ?? IntPtr.Zero, destination?.Anchor);
            blockTouch = false;
            SetDirect(true);
            if (practice) WaitForLift();
            if (target == null && !practice) Notice("未连接输入框。点右上角「点选输入框」后继续。");
            RenderWriter();
        }

        private void WaitForLift()
        {
            blockTouch = true;
            var release = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            release.Tick += (_, __) => { release.Stop(); blockTouch = false; };
            release.Start();
        }

        private void SetDirect(bool enable, bool resuming = false)
        {
            if (!resuming) StopInput();
            if (!writing) return;
            if (enable && !sending && IsActive && Desktop.GetForegroundWindow() == hwnd)
            {
                if (pads.Count == 0) RefreshPads();
                direct = pads.Count > 0 && PadDevice.Register(hwnd);
                if (direct)
                {
                    idle.Start();
                    if (!testing && !resuming)
                    {
                        restorePointer = Desktop.GetCursorPos(out startPointer);
                        var mid = Board.PointToScreen(new Point(Board.ActualWidth/2, Board.ActualHeight/2));
                        Desktop.SetCursorPos((int)mid.X, (int)mid.Y);
                    }
                }
                else message = "触控板直写不可用，请按住左键拖写。";
            }
            else if (enable)
            {
                armWhenActive = true;
                message = "点一下窗口开始手写，按 Tab 可切换模式。";
            }
            Board.Cursor = direct ? Cursors.None : Cursors.Pen;
            RenderWriter();
        }

        private void EndContact()
        {
            page.Feed(new Contact(ContactPhase.Up));
            Board.InvalidateVisual();
        }

        internal void StopInput()
        {
            StopCountdown();
            armWhenActive = false;
            cursor.Release();
            idle.Stop();
            if (direct) PadDevice.Register(IntPtr.Zero);
            direct = false;
            EndMouseLine();
            EndContact();
            Board.Cursor = Cursors.Pen;
            if (sending && !cleaned) return;
            if (restorePointer && IsActive && Desktop.GetForegroundWindow() == hwnd)
                Desktop.SetCursorPos(startPointer.X, startPointer.Y);
            restorePointer = false;
        }

        private void PauseOnBlur()
        {
            if (!writing || cleaned || Choosing) return;
            StopInput();
            queued = -1;
            choiceOnRelease = Key.None;
            confirmOnRelease = false;
            if (sending) return;
            Connect(null, wasPractice);
            Notice("已暂停。点选输入框或在目标输入框按快捷键继续。");
        }

        private void OnEngine(string name)
        {
            if (cleaned) return;
            checkedInk = true; engine = name;
            RenderHome();
            if (writing)
            {
                if (engine == null) pending = false;
                RenderWriter();
            }
        }

        private void RenderHome()
        {
            Shortcut.Children.Clear();
            var keys = (hotkey ?? (initialized ? "快捷键被占用" : Desktop.DefaultHotkey)).Split('+');
            foreach (var key in keys)
            {
                if (Shortcut.Children.Count != 0)
                    Shortcut.Children.Add(new TextBlock { Text = "+", Foreground = (Brush)FindResource("Mute"),
                        Margin = new Thickness(7, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
                Shortcut.Children.Add(new Border {
                    CornerRadius = new CornerRadius(6), BorderBrush = new SolidColorBrush(Color.FromRgb(197, 212, 202)),
                    Background = Brushes.White, BorderThickness = new Thickness(1,1,1,2), Padding = new Thickness(10,2,10,2),
                    Child = new TextBlock { Text = key.Trim(), FontSize = 14, FontFamily = new FontFamily("Segoe UI"),
                        VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold }
                });
            }
            bool ok = pads.Count != 0 && engine != null && hotkey != null;
            StatusLight.Fill = ok ? new SolidColorBrush(Color.FromRgb(54,129,94)) : (Brush)FindResource("Seal");
            HomeStatus.Text = !checkedInk ? "正在加载 Windows 手写识别器…" :
                engine == null ? "请在 Windows 设置的中文语言选项中安装“手写”，然后重启指墨。" :
                hotkey == null ? "快捷键被占用。可先试写并复制，或关闭冲突程序后重启。" :
                pads.Count == 0 ? "未检测到精密触控板，仍可按住鼠标左键拖写。" :
                "触控板已连接   ·   Windows 简体中文识别   ·   本机运行";
            HomeStatus.ToolTip = pads.Count == 0 ? engine : engine + "  /  " + pads[0].RangeX + " × " + pads[0].RangeY;
            Practice.IsEnabled = !checkedInk || engine != null;
            PickTarget.IsEnabled = Practice.IsEnabled;
            HomeGuide.Text = !preferInline ? "当前为草稿模式。按回车整段写入，F4 切换为直接上屏。" :
                inlineDelay == 0 ? "按数字选字或按空格选首项，立即写进输入框。" :
                "停笔 " + DelayLabel(inlineDelay) + "自动写入首选，按数字可立即选字。";
        }

        private void CreateButtons()
        {
            for (int i = 0; i < MaxChoices; i++)
            {
                int index = i;
                var b = new Button {
                    Height = 49, Margin = new Thickness(0,0,4,0), Padding = new Thickness(4,3,4,3),
                    Background = i == 0 ? (Brush)FindResource("Soft") : Brushes.White, BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(i == 0 ? Color.FromRgb(179,205,191) : Color.FromRgb(225,231,226))
                };
                b.Click += (_, __) => Pick(index);
                choices[i] = b;
                Candidates.Children.Add(b);
            }
        }

        private void RenderWriter()
        {
            if (!writing || Choosing) return;
            bool copy = target == null && wasPractice;
            ShowWritingMode();
            ShowOutputMode();
            TitleText.Text = target == null ? (wasPractice ? "仅试写" : "未连接输入框") : "写入 " + target.App;
            TitleText.ToolTip = TitleText.Text;
            BufferText.Text = buffer;
            BufferHint.Visibility = buffer.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            DeleteLetter.IsEnabled = buffer.Length != 0;
            BufferView.ScrollToRightEnd();
            Mode.Content = direct ? "触控板  ·  Tab 切鼠标" : "鼠标  ·  Tab 切直写";
            StrokeCount.Text = page.Count == 0 ? "" : page.Count + " 笔";
            Undo.IsEnabled = page.Count > 0 || previousInk != null;
            Undo.ToolTip = page.Count == 0 && previousInk != null ? "恢复刚才自动选取的笔迹（退格）" : "撤销一笔（退格）";
            Erase.IsEnabled = page.Count > 0;
            bool show = options.Length > 0 && !page.Drawing;
            Hint.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            CandidateStrip.Visibility = show ? Visibility.Visible : Visibility.Hidden;
            if (!show)
            {
                Hint.Text = checkedInk && engine == null ? "未找到 Windows 简体中文手写识别器" :
                    page.Drawing ? (Board.WholeLine ? "抬手换笔，字与字之间留一点空" : "抬手换笔，写完一个字再选字") :
                    pending ? "正在识别…" : page.Count > 0 ? "没有识别结果，试试补一笔或重写" :
                    previousInk != null ? "已暂存首选，可以接着写。退格可恢复上次笔迹" :
                    Board.WholeLine ? (direct ? "单指从左到右连写两三个字，不用按下" : "按住左键拖写，从左到右写两三个字") :
                    direct ? "单指在触控板上轻写，不用按下" : "在上方按住鼠标左键拖写";
            }
            else
            {
                Candidates.Columns = pageSize;
                for (int i = 0; i < MaxChoices; i++)
                {
                    var b = choices[i];
                    if (i >= pageSize || offset + i >= options.Length)
                    {
                        b.Visibility = i >= pageSize ? Visibility.Collapsed : Visibility.Hidden;
                        b.Content = null; b.ToolTip = null;
                        System.Windows.Automation.AutomationProperties.SetName(b, "");
                        continue;
                    }
                    string word = options[offset+i];
                    b.Visibility = Visibility.Visible;
                    var panel = new Grid();
                    panel.Children.Add(new TextBlock { Text = (i+1).ToString(), FontSize = 10,
                        FontFamily = new FontFamily("Segoe UI"), Foreground = (Brush)FindResource("Mute"),
                        Margin = new Thickness(0,0,29,24), HorizontalAlignment = HorizontalAlignment.Left });
                    panel.Children.Add(new Viewbox { Height = 31, MaxWidth = 370.0/pageSize - 24, Margin = new Thickness(7,3,0,0),
                        Child = new TextBlock { Text = word, FontSize = 25, FontFamily = new FontFamily("Microsoft YaHei UI, SimSun-ExtB") }
                    });
                    b.Content = panel;
                    b.ToolTip = "按 " + (i+1) + " 选「" + word + "」";
                    System.Windows.Automation.AutomationProperties.SetName(b, (i+1) + " " + word);
                }
                Previous.IsEnabled = offset != 0;
                Next.IsEnabled = offset + pageSize < options.Length;
            }
            Footer.Foreground = (Brush)FindResource(message == null ? "Mute" : "Seal");
            int visibleCount = Math.Min(pageSize, options.Length-offset);
            string digits = visibleCount == 1 ? "1" : "1–" + visibleCount;
            string action = copy ? "复制" : "写入";
            Footer.Text = message ?? (Inline ?
                (show ? digits + " 立即写入    空格选首项    ← → 翻页    Esc 收起" :
                "选字即写入    F3 调停笔时间    F4 切草稿    Esc 收起") :
                target == null && !copy ? "点选输入框后可以直接写入    Ctrl+C 手动复制" :
                show ? digits + " 选择    空格选首项    ← → 翻页    回车" + action :
                "数字选择    退格撤销    回车" + action + "    Esc 取消");
        }

        private void Notice(string text)
        {
            message = text;
            RenderWriter();
        }

        private void OnPageChanged()
        {
            Board.InvalidateVisual();
            if (page.Drawing && page.Lines[page.Count-1].Count > 1) return;
            StopCountdown();
            allowAdvance = page.Drawing;
            debounce.Stop();
            queued = -1; offset = 0; pending = false; message = null;
            options = Array.Empty<string>();
            if (!sending) RenderWriter();
        }

        private void OnLift()
        {
            Board.InvalidateVisual();
            if (page.Count == 0 || cleaned || (checkedInk && engine == null)) return;
            pending = true;
            debounce.Stop(); debounce.Start();
            RenderWriter();
        }

        private void Recognize()
        {
            debounce.Stop();
            if (!writing || page.Drawing || page.Count == 0 || cleaned) return;
            recognition.Request(page.Revision, page.Snapshot(), Board.Aspect, Board.WholeLine);
        }

        private void OnCandidates(int revision, string[] words, string error)
        {
            if (cleaned || !writing || revision != page.Revision || page.Drawing) return;
            pending = false;
            options = words;
            pageSize = VisibleChoices(words);
            offset = 0;
            int command = queued;
            queued = -1;
            if (error != null) message = error;
            RenderWriter();
            if (command >= 0 && IsActive && words.Length != 0)
            {
                if (command == ConfirmCommand) Deliver();
                else if (command == CopyCommand) CopyText();
                else Pick(command);
            }
            else StartCountdown();
        }

        private bool Defer(int action)
        {
            if (!pending) return false;
            queued = action;
            if (debounce.IsEnabled) Recognize();
            return true;
        }

        internal void Pick(int index)
        {
            if (sending || !writing || page.Drawing || index < 0 || index >= MaxChoices || Defer(index)) return;
            if (index >= pageSize || offset + index >= options.Length) return;
            previousInk = null;
            if (Inline) { SendText(options[offset + index]); return; }
            buffer += options[offset + index];
            page.Clear();
        }

        private void ScrollPage(int direction)
        {
            StopCountdown();
            int next = offset + direction * pageSize;
            if (next < 0 || next >= options.Length) return;
            offset = next;
            Notice(null);
        }

        private void Backspace()
        {
            if (page.Count != 0) page.Undo();
            else if (previousInk != null) RestoreAutoPick();
            else RemoveLetter(null,null);
        }

        private void RemoveLetter(object sender, RoutedEventArgs e)
        {
            if (buffer.Length == 0) return;
            previousInk = null;
            StopCountdown();
            var starts = StringInfo.ParseCombiningCharacters(buffer);
            buffer = buffer.Substring(0, starts[starts.Length-1]);
            Notice(null);
        }

        private string PreparedText()
        {
            if (page.Drawing || (page.Count != 0 && options.Length == 0)) return null;
            return buffer + (options.Length > 0 ? options[offset] : "");
        }

        private void CopyText()
        {
            if (sending || Defer(CopyCommand)) return;
            string text = PreparedText();
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                Clipboard.SetText(text);
                inlineSession = false;
                lastWritten = "";
                previousInk = null;
                buffer = text; page.Clear();
                Notice("已复制，可继续写或按 Esc 收起。");
            }
            catch (Exception) { Notice("剪贴板正忙，请稍后按 Ctrl+C 重试。"); }
        }

        internal void Deliver()
        {
            if (!writing || sending || Choosing || !IsActive || Defer(ConfirmCommand)) return;
            if (target == null)
            {
                if (wasPractice) CopyText();
                else BeginTargetPick(null, null);
                return;
            }
            var text = PreparedText();
            if (!string.IsNullOrEmpty(text)) SendText(text);
        }

        private void Finish(bool home)
        {
            StopInput();
            writing = false;
            choiceOnRelease = Key.None;
            blockTouch = false; confirmOnRelease = false;
            target = null;
            lastWritten = "";
            LastWord.Text = "";
            buffer = "";
            previousInk = null;
            BufferText.Text = "";
            foreach (var b in choices) { b.Content = null; b.ToolTip = null; }
            page.Clear();
            if (!home) Hide();
            Writer.Visibility = HomeButton.Visibility = OutputMode.Visibility = Visibility.Collapsed;
            Home.Visibility = Visibility.Visible;
            TitleText.Text = "触控板手写"; TitleText.ToolTip = null;
            RenderHome();
            if (home) { BringForward(); CenterOn(hwnd); }
        }

        private void CancelSession()
        {
            if (sending) return;
            if (Choosing) { CancelTargetPick(null, null); return; }
            if (!writing) { Hide(); return; }
            var previous = target;
            bool practice = wasPractice;
            Finish(practice);
            if (previous != null && previous.Exists()) Desktop.SetForegroundWindow(previous.Window);
        }

        private void BeginMouse(object sender, MouseButtonEventArgs e)
        {
            if (direct || sending || !writing || !Board.CaptureMouse()) return;
            mouseStroke = true; e.Handled = true;
            page.Feed(Board.MouseSample(e.GetPosition(Board)));
        }

        private void MoveMouse(object sender, MouseEventArgs e)
        {
            if (!mouseStroke || direct || sending) return;
            if (e.LeftButton != MouseButtonState.Pressed) { EndMouseLine(); return; }
            page.Feed(Board.MouseSample(e.GetPosition(Board)));
        }

        private void EndMouseLine()
        {
            if (!mouseStroke) return;
            mouseStroke = false;
            if (Board.IsMouseCaptured) Board.ReleaseMouseCapture();
            EndContact();
        }

        private void EndMouse(object sender, MouseButtonEventArgs e)
        {
            if (mouseStroke && !direct && !sending) page.Feed(Board.MouseSample(e.GetPosition(Board)));
            EndMouseLine();
        }
        private void LostMouse(object sender, MouseEventArgs e) => EndMouseLine();

        private void KeyPressed(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (sending) { e.Handled = true; return; }
            if (key == Key.Escape) { e.Handled = true; if (!e.IsRepeat) CancelSession(); return; }
            if (!writing || Choosing) return;
            if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.C)
            { e.Handled = true; if (!e.IsRepeat) CopyText(); return; }
            if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.Z)
            { e.Handled = true; if (!e.IsRepeat) Backspace(); return; }
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            if (Inline && ChoiceIndex(key) >= 0)
            {
                StopCountdown();
                choiceRevision = page.Revision;
                choiceOnRelease = key;
            }
            else if (key >= Key.D1 && key <= Key.D6) Pick(key - Key.D1);
            else if (key >= Key.NumPad1 && key <= Key.NumPad6) Pick(key - Key.NumPad1);
            else switch (key)
            {
                case Key.Enter: StopCountdown(); confirmOnRelease = true; break;
                case Key.Space: Pick(0); break;
                case Key.Back: Backspace(); break;
                case Key.Delete: page.Clear(); break;
                case Key.Tab: ChangeMode(null,null); break;
                case Key.F2: SetLayout(!Board.WholeLine); break;
                case Key.F3: CycleDelay(null,null); break;
                case Key.F4: ChangeOutput(null,null); break;
                case Key.G: ChangeGrid(null,null); break;
                case Key.Left: case Key.PageUp: ScrollPage(-1); break;
                case Key.Right: case Key.PageDown: ScrollPage(1); break;
                default: e.Handled = false; break;
            }
        }

        private void KeyReleased(object sender, KeyEventArgs e)
        {
            if (e.Key == choiceOnRelease && choiceOnRelease != Key.None)
            {
                e.Handled = true;
                choiceOnRelease = Key.None;
                if (Inline && choiceRevision == page.Revision && !Choosing) Pick(ChoiceIndex(e.Key));
                return;
            }
            if (e.Key != Key.Enter || !confirmOnRelease) return;
            confirmOnRelease = false; e.Handled = true;
            Deliver();
        }

        private void ChangeGrid(object sender, RoutedEventArgs e)
        { Board.ShowGrid = !Board.ShowGrid; Board.InvalidateVisual(); }
        private void ChangeMode(object sender, RoutedEventArgs e) { message = null; SetDirect(!direct); }
        private void DragTitle(object sender, MouseButtonEventArgs e)
        {
            if (ReferenceEquals(sender, e.OriginalSource) && e.LeftButton == MouseButtonState.Pressed && !sending)
                DragMove();
        }
        private void UndoClick(object sender, RoutedEventArgs e) => Backspace();
        private void ClearClick(object sender, RoutedEventArgs e) => page.Clear();
        private void NextPage(object sender, RoutedEventArgs e) => ScrollPage(1);
        private void PrevPage(object sender, RoutedEventArgs e) => ScrollPage(-1);
        private void GoHome(object sender, RoutedEventArgs e) { if (!sending) Finish(true); }
        private void TryWriting(object sender, RoutedEventArgs e) => StartSession(null, true);
        private void Confirm(object sender, RoutedEventArgs e) => Deliver();
        private void Cancel(object sender, RoutedEventArgs e) => CancelSession();
        private void Minimize(object sender, RoutedEventArgs e)
        {
            if (sending) return;
            if (Choosing) EndPick();
            if (writing)
            {
                PauseOnBlur();
                if (page.Count == 0 && buffer.Length == 0) { Finish(false); return; }
            }
            Hide();
        }
        private void ExitApp(object sender, RoutedEventArgs e) => Close();

        internal void Cleanup()
        {
            if (cleaned) return;
            cleaned = true;
            pickTimer.Stop();
            StopInput();
            debounce.Stop();
            if (initialized && hotkey != null && !testing) Desktop.UnregisterHotKey(hwnd, Desktop.HotkeyId);
            source?.RemoveHook(WndProc);
            recognition.Dispose();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            menu?.Dispose(); icon?.Dispose();
        }
    }
}
