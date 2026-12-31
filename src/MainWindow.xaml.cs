using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace TufControl;

public partial class MainWindow : Window, IComponentConnector, IStyleConnector
{
	private sealed class ProfileAcc
	{
		public double Seconds;

		public readonly RunningStats CpuTemp = new RunningStats();

		public readonly RunningStats CpuLoad = new RunningStats();

		public readonly RunningStats CpuFan = new RunningStats();

		public readonly RunningStats BatteryDraw = new RunningStats();
	}

	private sealed record MonitorTile(Metric Metric, MetricChart Chart, TextBlock Current, TextBlock Min, TextBlock Avg, TextBlock Max, TextBlock Seg);

	public sealed record HeaderItem(string Name, string Icon, bool IsActive, string Hint, string Display);

	private sealed record StartupChoice(string Mode, string Profile, string Label);

	private AdvisorReport? adviceReport;

	private int adviceRun;

	private MetricLog history;

	private DateTime segStart = DateTime.Now;

	private DateTime lastSample = DateTime.Now;

	private DateTime lastCurrent = DateTime.Now;

	private readonly Dictionary<string, ProfileAcc> profileAcc = new Dictionary<string, ProfileAcc>();

	private double onBatterySec;

	private double energyWh;

	private readonly bool readOnly;

	private readonly AsusHardware hardware;

	private readonly Thermal thermal;

	private readonly WindowsPower windowsPower = new WindowsPower();

	private readonly NvidiaSensor nvidia = new NvidiaSensor();

	private readonly SystemSensor system = new SystemSensor();

	private readonly Controller controller;

	private readonly Store store;

	private Settings settings = new Settings();

	private string selected = "Dengeli";

	private bool loading = true;

	private bool quitting;

	private bool autoPaused;

	private bool ticking;

	private bool editDirty;

	private bool ordering;

	private bool navigating;

	private readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);

	private readonly DispatcherTimer timer = new DispatcherTimer
	{
		Interval = TimeSpan.FromSeconds(3L)
	};

	private readonly NotifyIcon tray;

	private string[] conflicts = Array.Empty<string>();

	private Snapshot? latest;

	private Capabilities? capabilities;

	private DateTimeOffset nextAuto = DateTimeOffset.MaxValue;

	private DateTimeOffset lastThermalCheck = DateTimeOffset.MinValue;

	private Profile? applied;

	private int retries;

	private bool? previousAc;

	private string[] logLines = Array.Empty<string>();

	private DateTimeOffset nextGpu = DateTimeOffset.MinValue;

	private GpuStats gpuStats = new GpuStats(null, null, null, null, null, null);

	private SystemStats? lastSys;

	private string? autoProfile;

	private int autoStable;

	private bool externalDisplay = SystemSensor.ExternalDisplayConnected();

	private bool startupApply;

	private bool ecoPending;

	private bool thermalPending;

	private int ecoTries;

	private int thermalTries;

	private DateTimeOffset ecoRetryAt;

	private DateTimeOffset thermalRetryAt;

	private string? pendingName;

	private Profile? requested;

	private readonly List<MonitorTile> tiles = new List<MonitorTile>();

	private readonly List<(Metric Metric, TextBlock Text)> historyStats = new List<(Metric, TextBlock)>();

	private readonly DateTime sessionStart = DateTime.Now;

	private TimeSpan monitorWindow = TimeSpan.FromMinutes(5L);

	private TimeSpan historyWindow = TimeSpan.FromMinutes(6L);

	private Metric mCpuTemp;

	private Metric mGpuTemp;

	private Metric mCpuLoad;

	private Metric mGpuLoad;

	private Metric mCpuClock;

	private Metric mGpuClock;

	private Metric mGpuPower;

	private Metric mCpuFan;

	private Metric mGpuFan;

	private Metric mMem;

	private Metric mBattery;

	private Metric mVram;

	private readonly ObservableCollection<AppRule> rules = new ObservableCollection<AppRule>();

	private static readonly HashSet<string> GpuServiceProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"dwm", "csrss", "explorer", "nvcontainer", "NVDisplay.Container", "nvsphelper64", "NVIDIA Share", "NVIDIA Overlay", "NVIDIA Web Helper", "NVIDIA app",
		"TufControl", "System", "Idle", "LockApp", "CrossDeviceResume", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "TextInputHost", "PhoneExperienceHost",
		"Widgets", "WidgetService", "ApplicationFrameHost", "SystemSettings", "msedgewebview2", "RuntimeBroker", "ShellHost"
	};

	private const int GpuIdleUsage = 10;

	private const double MaxRpm = 6500.0;

	private static readonly System.Windows.Media.Color[] ModeColors = new System.Windows.Media.Color[3]
	{
		System.Windows.Media.Color.FromRgb(byte.MaxValue, 45, 70),
		System.Windows.Media.Color.FromRgb(byte.MaxValue, 45, 70),
		System.Windows.Media.Color.FromRgb(byte.MaxValue, 45, 70)
	};

	private static readonly FanPoint[] SilentPreset = new FanPoint[8]
	{
		new FanPoint(30, 0),
		new FanPoint(40, 0),
		new FanPoint(50, 25),
		new FanPoint(60, 35),
		new FanPoint(70, 50),
		new FanPoint(80, 70),
		new FanPoint(90, 100),
		new FanPoint(100, 100)
	};

	private static readonly FanPoint[] PerformancePreset = new FanPoint[8]
	{
		new FanPoint(30, 30),
		new FanPoint(40, 35),
		new FanPoint(50, 45),
		new FanPoint(60, 60),
		new FanPoint(70, 75),
		new FanPoint(80, 90),
		new FanPoint(90, 100),
		new FanPoint(100, 100)
	};

	private static readonly System.Windows.Media.Brush SeriesCpuTemp = Ink.Freeze(new SolidColorBrush(System.Windows.Media.Color.FromRgb(byte.MaxValue, 138, 61)));

	private static readonly System.Windows.Media.Brush SeriesGpuTemp = Ink.Freeze(new SolidColorBrush(System.Windows.Media.Color.FromRgb(61, 214, 140)));

	private static readonly System.Windows.Media.Brush SeriesCpuLoad = Ink.Freeze(new SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 141, byte.MaxValue)));

	private static readonly System.Windows.Media.Brush SeriesGpuPower = Ink.Freeze(new SolidColorBrush(System.Windows.Media.Color.FromRgb(167, 139, 250)));

	private static readonly Style TileLabel = new Style(typeof(TextBlock))
	{
		Setters = 
		{
			(SetterBase)new Setter(TextBlock.FontSizeProperty, 14.0),
			(SetterBase)new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold)
		}
	};

	private (string Key, Metric Metric)[] HistoryMetrics => new (string, Metric)[12]
	{
		("cpu_temp", mCpuTemp),
		("gpu_temp", mGpuTemp),
		("cpu_load", mCpuLoad),
		("gpu_load", mGpuLoad),
		("cpu_clock", mCpuClock),
		("gpu_clock", mGpuClock),
		("gpu_power", mGpuPower),
		("cpu_fan", mCpuFan),
		("gpu_fan", mGpuFan),
		("memory", mMem),
		("battery_flow", mBattery),
		("vram", mVram)
	};

	public string[] ProfileNames => settings.Profiles.Select((Profile p) => p.Name).ToArray();

	private System.Windows.Controls.RadioButton[] NavItems => new System.Windows.Controls.RadioButton[7] { NavHome, NavMonitor, NavCooling, NavPower, NavAdvice, NavLogs, NavSettings };

	public MainWindow(bool readOnly, bool startup)
	{
		//IL_006d: Unknown result type (might be due to invalid IL or missing references)
		//IL_0072: Unknown result type (might be due to invalid IL or missing references)
		//IL_0084: Expected Obj, but got Unknown
		MainWindow mainWindow = this;
		this.readOnly = readOnly;
		InitializeComponent();
		SmoothScroll.Attach(this);
		Icon = Brand.WindowIcon();
		hardware = new AsusHardware(readOnly);
		thermal = new Thermal(readOnly);
		store = new Store(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TufControl"));
		controller = new Controller(hardware, (string message) =>
		{
			((DispatcherObject)mainWindow).Dispatcher.Invoke((Action)(() =>
			{
				mainWindow.Log(message);
			}));
		}, thermal, windowsPower)
		{
			GpuBusy = GpuBusyCheck
		};
		try
		{
			string path = System.IO.Path.Combine(store.DirectoryPath, "events.log");
			if (File.Exists(path))
			{
				logLines = File.ReadLines(path).TakeLast(200).ToArray();
				LogText.Text = string.Join(Environment.NewLine, logLines);
				LogText.ScrollToEnd();
			}
		}
		catch
		{
		}
		try
		{
			settings = store.Load();
		}
		catch (Exception ex)
		{
			SetStatus("Profil dosyası okunamadı; varsayılanlar yüklendi. " + ex.Message, "Warn");
			autoPaused = true;
		}
		History.Define(SeriesCpuTemp, SeriesGpuTemp, SeriesCpuLoad, SeriesGpuPower);
		BuildMonitor();
		InitHistory();
		CurvePreview.CpuBrush = Res("CpuBrush");
		CurvePreview.GpuBrush = Res("GpuBrush");
		bool onAcNow = SystemInformation.PowerStatus.PowerLineStatus != System.Windows.Forms.PowerLineStatus.Offline;
		pendingName = (readOnly ? null : (startup ? settings.StartupTarget(onAcNow, IsRunning) : (settings.AutoApply ? settings.Desired(onAcNow, IsRunning) : null)));
		selected = (pendingName != null && settings.Profiles.Any((Profile p) => p.Name == pendingName)) ? pendingName : settings.AcProfile;
		FillPickers();
		LoadProfile();
		loading = false;
		string[] warnings = Platform.Warnings();
		foreach (string warning in warnings)
		{
			Log(warning);
		}
		CpuEditor.Changed += Dirty;
		GpuEditor.Changed += Dirty;
		System.Windows.Controls.CheckBox[] array = new System.Windows.Controls.CheckBox[6] { CustomFans, PowerLimitEnabled, TempLimitEnabled, BoostEnabled, GpuEnabled, GpuTempEnabled };
		foreach (System.Windows.Controls.CheckBox obj2 in array)
		{
			obj2.Checked += (object _, RoutedEventArgs _) =>
			{
				mainWindow.UpdatePowerChart();
				mainWindow.Dirty();
			};
			obj2.Unchecked += (object _, RoutedEventArgs _) =>
			{
				mainWindow.UpdatePowerChart();
				mainWindow.Dirty();
			};
		}
		System.Windows.Controls.RadioButton[] array2 = new System.Windows.Controls.RadioButton[3] { BaseSilent, BaseBalanced, BaseTurbo };
		for (int num = 0; num < array2.Length; num++)
		{
			array2[num].Checked += (object _, RoutedEventArgs _) =>
			{
				if (!mainWindow.loading)
				{
					mainWindow.ApplyAccent(mainWindow.BaseMode);
					mainWindow.Dirty();
				}
			};
		}
		array2 = new System.Windows.Controls.RadioButton[3] { GpuModeKeep, GpuModeStd, GpuModeEco };
		for (int num = 0; num < array2.Length; num++)
		{
			array2[num].Checked += (object o, RoutedEventArgs _) =>
			{
				if (!mainWindow.loading)
				{
					if (o == mainWindow.GpuModeEco)
					{
						mainWindow.GpuEnabled.IsChecked = false;
						mainWindow.GpuTempEnabled.IsChecked = false;
					}
					mainWindow.Dirty();
				}
			};
		}
		Slider[] array3 = new Slider[3] { PowerSlider, SlowSlider, FastSlider };
		for (int num = 0; num < array3.Length; num++)
		{
			array3[num].ValueChanged += (object o, RoutedPropertyChangedEventArgs<double> _) =>
			{
				mainWindow.OrderPower((Slider)o);
				mainWindow.UpdatePowerChart();
				mainWindow.Dirty();
			};
		}
		array3 = new Slider[3] { TempSlider, GpuBoostSlider, GpuTargetSlider };
		for (int num = 0; num < array3.Length; num++)
		{
			array3[num].ValueChanged += (object _, RoutedPropertyChangedEventArgs<double> _) =>
			{
				mainWindow.Dirty();
			};
		}
		(Slider, System.Windows.Controls.CheckBox)[] array4 = new (Slider, System.Windows.Controls.CheckBox)[6]
		{
			(PowerSlider, PowerLimitEnabled),
			(SlowSlider, BoostEnabled),
			(FastSlider, BoostEnabled),
			(GpuBoostSlider, GpuEnabled),
			(GpuTargetSlider, GpuTempEnabled),
			(TempSlider, TempLimitEnabled)
		};
		for (int num = 0; num < array4.Length; num++)
		{
			var (slider, box) = array4[num];
			slider.ValueChanged += (object _, RoutedPropertyChangedEventArgs<double> _) =>
			{
				if (!mainWindow.loading && !mainWindow.ordering && box.IsEnabled && box.IsChecked != true)
				{
					box.IsChecked = true;
				}
			};
		}
		System.Windows.Controls.CheckBox[] winBoxes = new System.Windows.Controls.CheckBox[3] { WinEnabled, WinClockEnabled, WinBoost };
		foreach (System.Windows.Controls.CheckBox winBox in winBoxes)
		{
			winBox.Checked += (object _, RoutedEventArgs _) =>
			{
				mainWindow.UpdateWindowsCard();
				mainWindow.Dirty();
			};
			winBox.Unchecked += (object _, RoutedEventArgs _) =>
			{
				mainWindow.UpdateWindowsCard();
				mainWindow.Dirty();
			};
		}
		Slider[] winSliders = new Slider[3] { WinMinSlider, WinClockSlider, WinEppSlider };
		foreach (Slider winSlider in winSliders)
		{
			winSlider.ValueChanged += (object o, RoutedPropertyChangedEventArgs<double> _) =>
			{
				if (!mainWindow.loading && o == mainWindow.WinClockSlider && mainWindow.WinClockEnabled.IsChecked != true)
				{
					mainWindow.WinClockEnabled.IsChecked = true;
				}
				mainWindow.UpdateWindowsCard();
				mainWindow.Dirty();
			};
		}
		ProfileName.TextChanged += (object _, TextChangedEventArgs _) =>
		{
			mainWindow.Dirty();
		};
		AcPicker.SelectionChanged += AutoSettingChanged;
		BatteryPicker.SelectionChanged += AutoSettingChanged;
		AutoApply.Checked += AutoSettingChanged;
		AutoApply.Unchecked += AutoSettingChanged;
		UpdatePowerChart();
		UpdateSummary();
		tray = new NotifyIcon
		{
			Text = "TUF Control",
			Icon = Brand.TrayIcon(),
			Visible = !readOnly
		};
		ContextMenuStrip menu = new ContextMenuStrip
		{
			Items = 
			{
				{
					"TUF Control'ü aç",
					(System.Drawing.Image?)null,
					(EventHandler?)((object? _, EventArgs _) =>
					{
						((DispatcherObject)mainWindow).Dispatcher.Invoke((Action)mainWindow.Reveal);
					})
				},
				{
					"Otomatik uygulamayı duraklat",
					(System.Drawing.Image?)null,
					(EventHandler?)((object? _, EventArgs _) =>
					{
						((DispatcherObject)mainWindow).Dispatcher.Invoke((Action)(() =>
						{
							mainWindow.autoPaused = true;
							mainWindow.nextAuto = DateTimeOffset.MaxValue;
							mainWindow.Log("Bu oturum için otomatik uygulama duraklatıldı.");
						}));
					})
				},
				(ToolStripItem)new ToolStripSeparator(),
				{
					"Çıkış",
					(System.Drawing.Image?)null,
					(EventHandler?)((object? _, EventArgs _) =>
					{
						((DispatcherObject)mainWindow).Dispatcher.Invoke((Action)mainWindow.Quit);
					})
				}
			}
		};
		tray.ContextMenuStrip = menu;
		tray.DoubleClick += (object? _, EventArgs _) =>
		{
			((DispatcherObject)mainWindow).Dispatcher.Invoke((Action)mainWindow.Reveal);
		};
		Loaded += async (object _, RoutedEventArgs _) =>
		{
			await mainWindow.RefreshAsync();
			mainWindow.timer.Start();
		};
		timer.Tick += async (object? _, EventArgs _) =>
		{
			if (mainWindow.ticking || mainWindow.quitting)
			{
				return;
			}
			mainWindow.ticking = true;
			try
			{
				await mainWindow.TickAsync();
			}
			finally
			{
				mainWindow.ticking = false;
			}
		};
		Closing += (object? _, CancelEventArgs e) =>
		{
			if (!mainWindow.quitting)
			{
				e.Cancel = true;
				if (readOnly)
				{
					mainWindow.Quit();
				}
				else
				{
					mainWindow.Hide();
					mainWindow.tray.ShowBalloonTip(1500, "TUF Control", "İzleme bildirim alanında sürüyor.", ToolTipIcon.Info);
				}
			}
		};
		SourceInitialized += (object? _, EventArgs _) =>
		{
			Brand.StyleFrame(new WindowInteropHelper(mainWindow).Handle);
		};
		StateChanged += (object? _, EventArgs _) =>
		{
			bool flag = mainWindow.WindowState == WindowState.Maximized;
			mainWindow.Root.Margin = new Thickness(flag ? 7 : 0);
			mainWindow.Repaint();
			mainWindow.MaxButton.Content = (flag ? "\ue923" : "\ue922");
		};
		SystemEvents.PowerModeChanged += PowerEvent;
		RefreshStartup();
		if (readOnly)
		{
			ApplyButton.IsEnabled = false;
			StartupToggle.IsEnabled = false;
			SetStatus("Salt okunur oturum: donanıma ayar gönderilmez.", "Warn");
		}
		if (startup && !readOnly && !autoPaused)
		{
			if (settings.StartupMode == "firmware")
			{
				autoProfile = settings.Desired(onAcNow, IsRunning);
			}
			else
			{
				startupApply = true;
				nextAuto = DateTimeOffset.Now.AddSeconds(3.0);
			}
			TryAdoptBootState();
		}
		SyncBootInstall();
		SelectPage(0);
		ApplyLanguage();
	}

	private void ApplyLanguage()
	{
		Lang.Set(settings.Language);
		LangTr.IsChecked = !Lang.English;
		LangEn.IsChecked = Lang.English;
		Lang.Apply((DependencyObject)(object)this);
		FillStartupChoices();
		RefreshHeader();
		UpdateSummary();
		if ((object)adviceReport != null)
		{
			RenderAdvice(adviceReport);
		}
		if (tiles.Count > 0)
		{
			UpdateMonitor();
		}
		int range = RangePicker.SelectedIndex;
		RangePicker.SelectedIndex = -1;
		RangePicker.SelectedIndex = range;
		FrameworkElement[] array = new FrameworkElement[5] { History, CurvePreview, PowerChart, CpuEditor, GpuEditor };
		for (int i = 0; i < array.Length; i++)
		{
			array[i].InvalidateVisual();
		}
		foreach (MonitorTile tile in tiles)
		{
			tile.Chart.InvalidateVisual();
		}
	}

	public void PreviewLanguage(string code)
	{
		settings.Language = code;
		ApplyLanguage();
	}

	private void LanguageClick(object sender, RoutedEventArgs e)
	{
		string code = ((LangEn.IsChecked == true) ? "en" : "tr");
		if (code == settings.Language)
		{
			return;
		}
		try
		{
			Settings candidate = Copy(settings);
			candidate.Language = code;
			if (!readOnly)
			{
				store.Save(candidate);
			}
			settings = candidate;
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
		ApplyLanguage();
	}

	public void StartBackground()
	{
		timer.Start();
		RefreshAsync();
	}

	public void Reveal()
	{
		Show();
		if (WindowState == WindowState.Minimized)
		{
			WindowState = WindowState.Normal;
		}
		Activate();
		Topmost = true;
		Topmost = false;
		Repaint();
		RefreshAsync();
	}

	private void Repaint()
	{
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)(() =>
		{
			Root.InvalidateMeasure();
			Root.InvalidateVisual();
			UpdateLayout();
		}), (DispatcherPriority)7, Array.Empty<object>());
	}

	private void PowerEvent(object sender, PowerModeChangedEventArgs e)
	{
		if (e.Mode == PowerModes.Suspend)
		{
			try
			{
				((DispatcherObject)this).Dispatcher.Invoke((Action)(() =>
				{
					EndSegment("sleep");
				}));
			}
			catch
			{
			}
		}
		if (e.Mode != PowerModes.Resume)
		{
			return;
		}
		((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)(() =>
		{
			applied = null;
			autoProfile = null;
			controller.ForgetMode();
			StartSegment();
			if (settings.AutoApply && !readOnly && !autoPaused)
			{
				nextAuto = DateTimeOffset.Now.AddSeconds(15.0);
				retries = 0;
				Log("Uykudan dönüş: donanımın hazır olması bekleniyor.");
			}
		}), Array.Empty<object>());
	}

	private void Log(string message)
	{
		if (!readOnly)
		{
			store.Log(message);
		}
		logLines = logLines.Append($"{DateTime.Now:HH:mm:ss}  {message}").TakeLast(200).ToArray();
		LogText.Text = string.Join(Environment.NewLine, logLines);
		LogText.ScrollToEnd();
		StatusText.Text = message;
	}

	private void SetStatus(string message, string key)
	{
		StatusText.Text = Lang.T(message);
		StatusDot.Fill = Res(key);
	}

	private System.Windows.Media.Brush Res(string key)
	{
		return (System.Windows.Media.Brush)FindResource(key);
	}

	private static bool IsEditorPage(int index)
	{
		if ((uint)(index - 2) <= 1u)
		{
			return true;
		}
		return false;
	}

	public void SelectPage(int index)
	{
		if (Pages != null)
		{
			// Entering Cooling/Power from elsewhere: open the editor on the profile that is actually running.
			if (IsEditorPage(index) && !IsEditorPage(Pages.SelectedIndex))
			{
				EditProfile(ActiveName);
			}
			Pages.SelectedIndex = index;
			ProfileBar.Visibility = ((!IsEditorPage(index)) ? Visibility.Collapsed : Visibility.Visible);
			navigating = true;
			NavItems[index].IsChecked = true;
			navigating = false;
			if (IsEditorPage(index))
			{
				ApplyAccent(BaseMode);
			}
			RefreshHeader();
			if (index == 1)
			{
				UpdateMonitor();
			}
			if (index == 6)
			{
				RefreshStartup();
				RefreshHistoryInfo();
				RefreshBootInfo();
			}
			if (index == 4)
			{
				RefreshAdvice();
			}
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)(() =>
			{
				Lang.Apply((DependencyObject)(object)Pages);
			}), (DispatcherPriority)6, Array.Empty<object>());
		}
	}

	private void Navigate(object sender, RoutedEventArgs e)
	{
		if (!navigating && Pages != null)
		{
			object[] navItems = NavItems;
			SelectPage(Array.IndexOf(navItems, sender));
		}
	}

	private void ShowCooling(object sender, RoutedEventArgs e)
	{
		SelectPage(2);
	}

	// The profile currently running on the hardware (or about to be applied at startup).
	private string? ActiveName => applied?.Name ?? pendingName;

	private bool OnEditorPage => Pages != null && IsEditorPage(Pages.SelectedIndex);

	private void RefreshHeader()
	{
		string active = ActiveName;
		bool editing = OnEditorPage;
		UpdateEditState();
		HeaderProfiles.ItemsSource = settings.Profiles.Select((Profile p) =>
		{
			List<string> list = new List<string>();
			if (p.Name == settings.AcProfile)
			{
				list.Add(Lang.T("prizde"));
			}
			if (p.Name == settings.BatteryProfile)
			{
				list.Add(Lang.T("bataryada"));
			}
			list.AddRange(from r in settings.AppRules
				where r.Profile == p.Name
				select r.Process + Lang.T(".exe açıkken"));
			bool edited = editing && p.Name == selected;
			string hint = Lang.T("Tıkla ve uygula") + ((list.Count > 0) ? (Lang.T(" · otomatik: ") + string.Join(", ", list)) : "") + ((p.Name == active) ? Lang.T(" · şu an etkin") : "") + (edited ? Lang.T(" · şu an düzenleniyor") : "");
			string icon = ((p.GpuMode == 2) ? "\ue83f" : ((p.Mode == 1) ? "\ue945" : ((p.Mode == 2) ? "\ue708" : "\ue7e8")));
			return new HeaderItem(p.Name, icon, p.Name == active, hint, edited ? (p.Name + " ✎") : p.Name);
		}).ToList();
	}

	private async void HeaderProfileClick(object sender, RoutedEventArgs e)
	{
		object dataContext = ((FrameworkElement)sender).DataContext;
		HeaderItem item = dataContext as HeaderItem;
		if ((object)item == null)
		{
			return;
		}
		if (readOnly)
		{
			SetStatus("Salt okunur oturum: " + item.Name + " uygulanmadı.", "Warn");
			RefreshHeader();
			return;
		}
		if (conflicts.Length != 0)
		{
			Log(Lang.T("Armoury Crate / G-Helper açık; ayarlar üstüne yazılıp doğrulanacak."));
		}
		Profile p = settings.Profiles.FirstOrDefault((Profile x) => x.Name == item.Name);
		if (p != null)
		{
			bool ok = await ApplyAsync(p.Clone());
			// The header chip is "make this the active profile"; keep the editor on the same one.
			if (ok && !EditProfile(p.Name) && editDirty && p.Name != selected)
			{
				SetStatus(Lang.F("{0} uygulandı. Editörde {1} için kaydedilmemiş değişiklikler var; o yüzden editör {1} üzerinde kaldı.", p.Name, selected), "Warn");
			}
			RefreshHeader();
		}
	}

	private void HeaderNewProfile(object sender, RoutedEventArgs e)
	{
		SelectPage(2);
	}

	private void ApplyAccent(int mode)
	{
		System.Windows.Media.Color c = ModeColors[Math.Clamp(mode, 0, 2)];
		Resources["Accent"] = Ink.Freeze(new SolidColorBrush(c));
		Resources["AccentSoft"] = Ink.Freeze(new SolidColorBrush(System.Windows.Media.Color.FromArgb(34, c.R, c.G, c.B)));
		if (PowerChart != null)
		{
			PowerChart.Accent = (System.Windows.Media.Brush)Resources["Accent"];
			PowerChart.InvalidateVisual();
		}
	}

	private void UpdateWindowsCard()
	{
		if (WinBody == null)
		{
			return;
		}
		WinBody.IsEnabled = WinEnabled.IsChecked == true;
		WinBody.Opacity = (WinBody.IsEnabled ? 1.0 : 0.45);
		WinClockSlider.Opacity = ((WinClockEnabled.IsChecked == true) ? 1.0 : 0.45);
		WinClockValue.Text = ((WinClockEnabled.IsChecked == true) ? $"{WinClockSlider.Value / 1000.0:0.0} GHz" : Lang.T("sınırsız"));
		double epp = WinEppSlider.Value;
		WinEppValue.Text = Lang.T((epp <= 20.0) ? "Performans" : ((epp <= 45.0) ? "Dengeli" : ((epp <= 70.0) ? "Serin" : "En verimli"))) + $" · {epp:0}";
		WinBoostNote.Text = Lang.T((WinBoost.IsChecked == true) ? "Kısa yüklerde taban hızın üstüne çıkabilir" : "Taban hızda kalır · daha serin, daha yavaş");
	}

	private void ShowWindowsLive(bool onAc)
	{
		try
		{
			WinLivePlan.Text = windowsPower.PlanName;
			WinLiveNow.Text = windowsPower.Read(onAc).Describe();
		}
		catch (Exception ex)
		{
			WinLiveNow.Text = ex.Message;
		}
	}

	private void UpdateSummary()
	{
		if (SumCpuTarget != null)
		{
			SumCpuTarget.Text = ((TempLimitEnabled.IsChecked == true) ? $"{TempSlider.Value:0} °C" : "Firmware");
			SumGpuTarget.Text = ((GpuTempEnabled.IsChecked == true) ? $"{GpuTargetSlider.Value:0} °C" : "87 °C");
			bool custom = CustomFans.IsChecked == true;
			TextBlock sumFanMode = SumFanMode;
			string text;
			if (custom)
			{
				text = (CpuEditor.Points.All((FanPoint p) => p.Percent == 100) ? "Tam hız" : "Özel");
			}
			else
			{
				text = "Otomatik";
			}
			sumFanMode.Text = text;
			TextBlock sumProfile = SumProfile;
			object[] array = new object[1];
			string n = ProfileName.Text.Trim();
			array[0] = ((n != null && n.Length > 0) ? n : selected);
			sumProfile.Text = Lang.F("Fan eğrisi · {0}", array);
			CurvePreview.Cpu = CpuEditor.Points;
			CurvePreview.Gpu = GpuEditor.Points;
			CurvePreview.Custom = custom;
			CurvePreview.InvalidateVisual();
		}
	}

	private void FillPickers()
	{
		bool was = loading;
		loading = true;
		string[] names = settings.Profiles.Select((Profile p) => p.Name).ToArray();
		ProfilePicker.ItemsSource = names;
		ProfilePicker.SelectedItem = selected;
		AcPicker.ItemsSource = names;
		BatteryPicker.ItemsSource = names;
		AcPicker.SelectedItem = settings.AcProfile;
		BatteryPicker.SelectedItem = settings.BatteryProfile;
		AutoApply.IsChecked = settings.AutoApply;
		ExternalStd.IsChecked = settings.ExternalStandard;
		RecordHistoryBox.IsChecked = settings.RecordHistory;
		BootEarlyBox.IsChecked = settings.BootEarly;
		FillStartupChoices();
		rules.Clear();
		foreach (AppRule r in settings.AppRules)
		{
			rules.Add(r.Clone());
		}
		RulesList.ItemsSource = null;
		RulesList.ItemsSource = rules;
		RefreshHeader();
		loading = was;
	}

	private static Settings Copy(Settings s)
	{
		return JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(s));
	}

	private async void ApplyClick(object sender, RoutedEventArgs e)
	{
		if (conflicts.Length != 0)
		{
			Log(Lang.T("Armoury Crate / G-Helper açık; ayarlar üstüne yazılıp doğrulanacak."));
		}
		try
		{
			Profile p = SaveProfile();
			await ApplyAsync(p);
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}

	private void ShowCapabilities(Capabilities cap)
	{
		Gate(CustomFans, FanNote, cap.CpuCurve && cap.GpuCurve, "Kapalıyken firmware temel modun eğrisini kullanır.");
		Gate(PowerLimitEnabled, null, cap.Power, "");
		Gate(BoostEnabled, BoostNote, cap.Boost, "sPPT ≤ 54 W · fPPT ≤ 65 W");
		Gate(GpuEnabled, GpuNote, cap.Gpu, "CPU'dan GPU'ya aktarılan ek güç · 5–20 W");
		Gate(GpuTempEnabled, GpuTempNote, cap.Gpu, "65–87 °C · 75 altı deneysel");
		GpuModeHost.IsEnabled = cap.Eco;
		if (!cap.Eco)
		{
			GpuModeNote.Text = "Firmware Eco modunu bildirmiyor (ya da MUX yalnızca RTX modunda).";
			GpuModeNote.Foreground = Res("Warn");
		}
		Gate(TempLimitEnabled, TempNote, cap.Thermal, "60–90 °C · düşük hedef daha serin, daha yavaş");
		void Gate(System.Windows.Controls.CheckBox box, TextBlock? note, bool ok, string normal)
		{
			box.IsEnabled = ok;
			if (!ok && box.IsChecked == true)
			{
				bool was = loading;
				loading = true;
				box.IsChecked = false;
				loading = was;
			}
			if (note != null)
			{
				note.Text = (ok ? normal : "Firmware bu ayarı desteklediğini bildirmiyor");
				note.Foreground = Res(ok ? "TextMuted" : "Warn");
			}
		}
	}

	private void RememberLast(string name)
	{
		if (settings.LastProfile == name || !settings.Profiles.Any((Profile x) => x.Name == name))
		{
			return;
		}
		try
		{
			Settings c = Copy(settings);
			c.LastProfile = name;
			store.Save(c);
			settings = c;
		}
		catch
		{
		}
	}

	private static bool SameSettings(Profile? a, Profile b)
	{
		if (a != null)
		{
			return JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);
		}
		return false;
	}

	private async Task<bool> ApplyAsync(Profile p, bool waitForGate = false, bool auto = false, bool deferThermal = false)
	{
		if (readOnly)
		{
			SetStatus("Salt okunur oturum: işlem yapılmadı.", "Warn");
			return false;
		}
		Profile original = p;
		p = p.ForDisplays(externalDisplay, settings.ExternalStandard);
		bool promoted = p.GpuMode != original.GpuMode;
		if (!waitForGate && SameSettings(applied, p))
		{
			SetStatus(Lang.F("{0} zaten uygulanmış; değişiklik yok.", p.Name), "Good");
			return true;
		}
		if (waitForGate)
		{
			await gate.WaitAsync();
		}
		else if (!(await gate.WaitAsync(0)))
		{
			SetStatus("Önceki işlem tamamlanıyor; biraz sonra yeniden dene.", "Warn");
			return false;
		}
		ApplyButton.IsEnabled = false;
		SetStatus(Lang.F("{0} uygulanıyor…", p.Name), "TextMuted");
		try
		{
			bool ecoDeferred = false;
			ApplyResult result = await Task.Run(() =>
			{
				conflicts = Machine.Conflicts();
				ApplyResult applyResult = controller.Apply(p, Machine.ModelAllowed, conflicts.Length != 0, deferThermal);
				if (!applyResult.Success && applyResult.GpuBusy && p.GpuMode == 2)
				{
					Profile profile = p.Clone();
					profile.GpuMode = 0;
					ApplyResult applyResult2 = controller.Apply(profile, Machine.ModelAllowed, conflicts.Length != 0, deferThermal);
					if (applyResult2.Success)
					{
						ecoDeferred = true;
						return new ApplyResult(Success: true, "RTX meşgul; diğer ayarlar uygulandı, Eco birazdan yeniden denenecek.");
					}
					return applyResult2;
				}
				return applyResult;
			});
			if (result.Success)
			{
				if (ecoDeferred)
				{
					Profile rest = p.Clone();
					rest.GpuMode = 0;
					ecoPending = true;
					ecoTries = 0;
					ecoRetryAt = DateTimeOffset.Now.AddSeconds(45.0);
					Log(Lang.T(result.Message));
					p = rest;
				}
				else
				{
					ecoPending = false;
				}
				pendingName = null;
				RememberLast(original.Name);
				applied = p.Clone();
				requested = original.Clone();
				if (result.ThermalPending)
				{
					applied.LimitTemperature = false;
					thermalPending = true;
					thermalTries = 0;
					thermalRetryAt = DateTimeOffset.Now.AddSeconds(4.0);
					Log(Lang.T("CPU sıcaklık hedefi için sürücü henüz hazır değil; diğer ayarlar uygulandı, hedef birazdan yeniden denenecek."));
				}
				else
				{
					thermalPending = false;
				}
				autoPaused = false;
				retries = 0;
				nextAuto = DateTimeOffset.MaxValue;
				lastThermalCheck = DateTimeOffset.Now;
				if (promoted)
				{
					Log(Lang.T("Harici ekran bağlı: HDMI için RTX açık (Standart) tutuluyor."));
				}
				AppliedLabel.Text = Lang.F("Uygulandı: {0} · {1}", p.Name, DateTime.Now.ToString("HH:mm"));
				ApplyAccent(p.Mode);
				RefreshHeader();
				CpuLimit.Text = (p.LimitPower ? $"{p.CpuWatts} W" : "Firmware");
			}
			else
			{
				applied = null;
				if (result.Message.Contains("Geri dönüş de başarısız"))
				{
					autoPaused = true;
					nextAuto = DateTimeOffset.MaxValue;
				}
				else if (auto)
				{
					DateTimeOffset at = (nextAuto = StartupRetry.Next(++retries, DateTimeOffset.Now) ?? DateTimeOffset.Now.AddMinutes(5.0));
					Log(Lang.F("Uygulanamadı; {0} sn sonra yeniden denenecek.", (int)Math.Max(1.0, (at - DateTimeOffset.Now).TotalSeconds)));
				}
			}
			MainWindow mainWindow = this;
			string text;
			if (result.Success)
			{
				text = (ecoDeferred ? result.Message : Lang.F("{0} uygulandı.", p.Name));
			}
			else
			{
				text = result.Message;
			}
			MainWindow mainWindow2 = mainWindow;
			string message = text;
			string key;
			if (result.Success)
			{
				key = (ecoDeferred ? "Warn" : "Good");
			}
			else
			{
				key = "Bad";
			}
			mainWindow2.SetStatus(message, key);
			return result.Success;
		}
		catch (Exception ex)
		{
			autoPaused = true;
			nextAuto = DateTimeOffset.MaxValue;
			applied = null;
			Log(ex.Message);
			SetStatus(ex.Message, "Bad");
			return false;
		}
		finally
		{
			ApplyButton.IsEnabled = !readOnly;
			gate.Release();
		}
	}

	private async Task TickAsync()
	{
		await RefreshAsync();
		bool ext = await Task.Run((Func<bool>)SystemSensor.ExternalDisplayConnected);
		if (ext != externalDisplay)
		{
			externalDisplay = ext;
			Log(Lang.T(ext ? "Harici ekran bağlandı." : "Harici ekran çıkarıldı."));
			if (!readOnly && !quitting && settings.ExternalStandard)
			{
				Profile? profile = requested;
				if (profile != null && profile.GpuMode == 2)
				{
					await ApplyAsync(requested.Clone());
				}
			}
		}
		if (readOnly || autoPaused || quitting)
		{
			return;
		}
		if (ecoPending && DateTimeOffset.Now >= ecoRetryAt && requested != null)
		{
			ecoRetryAt = DateTimeOffset.Now.AddSeconds(45.0);
			if (++ecoTries > 8)
			{
				ecoPending = false;
				Log(Lang.T("RTX hâlâ meşgul; Eco'ya geçilemedi. Profili elle uygulayabilirsin."));
			}
			else if (await ApplyAsync(requested.Clone(), waitForGate: false, auto: true, deferThermal: true) && !ecoPending)
			{
				Log(Lang.T("Eco uygulandı."));
			}
		}
		if (thermalPending && DateTimeOffset.Now >= thermalRetryAt && requested != null)
		{
			thermalRetryAt = DateTimeOffset.Now.AddSeconds(5.0);
			if (++thermalTries > 12)
			{
				thermalPending = false;
				Log(Lang.T("CPU sıcaklık hedefi uygulanamadı; sürücü hazır olmadı. Profili elle uygulayabilirsin."));
			}
			else if (await ApplyAsync(requested.Clone(), waitForGate: false, auto: true, deferThermal: true) && !thermalPending)
			{
				Log(Lang.T("CPU sıcaklık hedefi uygulandı."));
			}
		}
		bool onAc;
		string situation;
		string text;
		if (settings.AutoApply || startupApply)
		{
			bool? flag = latest?.OnAc;
			if (flag.HasValue)
			{
				onAc = flag == true;
				Capabilities? capabilities = this.capabilities;
				if ((object)capabilities != null && capabilities.Mode)
				{
					situation = settings.Desired(onAc, IsRunning);
					if (startupApply)
					{
						string st = settings.StartupTarget(onAc, IsRunning);
						if (st != null)
						{
							text = st;
							goto IL_0571;
						}
					}
					text = situation;
					goto IL_0571;
				}
			}
			if (DateTimeOffset.Now >= nextAuto)
			{
				nextAuto = DateTimeOffset.MaxValue;
				DateTimeOffset? dateTimeOffset = StartupRetry.Next(++retries, DateTimeOffset.Now);
				if (dateTimeOffset.HasValue)
				{
					DateTimeOffset retryAt = dateTimeOffset.GetValueOrDefault();
					nextAuto = retryAt;
					Log("Açılış: donanım henüz hazır değil, sınırlı yeniden deneme planlandı.");
				}
				else
				{
					autoPaused = true;
					Log("Donanım hazır olmadı; bu oturum için otomatik uygulama durdu.");
				}
			}
			return;
		}
		goto IL_0711;
		IL_0711:
		// Drift watch: every 30 s read back what the firmware exposes; if another app
		// (Armoury Crate, ASUSOptimization, G-Helper) changed it, re-apply the profile.
		if (applied == null || requested == null || !(DateTimeOffset.Now - lastThermalCheck > TimeSpan.FromSeconds(30L)) || !(await gate.WaitAsync(0)))
		{
			return;
		}
		lastThermalCheck = DateTimeOffset.Now;
		VerifyItem[] drift;
		try
		{
			Profile check = applied.Clone();
			drift = await Task.Run(() => controller.Verify(check).Where((VerifyItem v) => v.Match == false).ToArray());
		}
		catch (Exception ex)
		{
			Log(ex.Message);
			return;
		}
		finally
		{
			gate.Release();
		}
		if (drift.Length != 0)
		{
			Log(Lang.T("Ayarlar dışarıdan değiştirilmiş; yeniden uygulanıyor:") + " " + Controller.Describe(drift));
			if (await ApplyAsync(requested.Clone(), waitForGate: false, auto: true, deferThermal: true))
			{
				Log(Lang.T("Ayarlar yeniden uygulandı ve doğrulandı."));
			}
		}
		return;
		IL_0571:
		string desired = text;
		bool due = DateTimeOffset.Now >= nextAuto;
		if (situation != autoProfile)
		{
			if (++autoStable >= 2)
			{
				due = true;
			}
		}
		else
		{
			autoStable = 0;
		}
		if (due)
		{
			nextAuto = DateTimeOffset.MaxValue;
			autoStable = 0;
			autoProfile = situation;
			AppRule rule = settings.AppRules.FirstOrDefault((AppRule r) => r.Profile == desired && IsRunning(r.Process));
			string why = ((rule != null) ? Lang.F("{0} açık", rule.Process) : Lang.T(onAc ? "prize takılı" : "bataryada"));
			if (await ApplyAsync(settings.Profiles.First((Profile p) => p.Name == desired).Clone(), waitForGate: false, auto: true, deferThermal: true))
			{
				startupApply = false;
				if (!ecoPending)
				{
					SetStatus(Lang.F("Otomatik: {0} uygulandı ({1}).", desired, why), "Good");
				}
			}
		}
		goto IL_0711;
	}

	// Prefers the live SMU Tctl over the ASUS EC value, which is filtered and sticks on plateaus.
	private Snapshot Sample()
	{
		Snapshot s = Machine.Sample(hardware);
		int? tctl = thermal.ReadTemperature();
		return tctl.HasValue ? (s with { CpuTemp = tctl }) : s;
	}

	public async Task RefreshAsync(bool wait = false)
	{
		if (wait)
		{
			await gate.WaitAsync();
		}
		else if (!(await gate.WaitAsync(0)))
		{
			return;
		}
		try
		{
			(Snapshot, string[], Capabilities, SystemStats) data = await Task.Run(() => (Sample(), Machine.Conflicts(), controller.Probe(), system.Read()));
			latest = data.Item1;
			conflicts = data.Item2;
			capabilities = data.Item3;
			SystemStats sys = (lastSys = data.Item4);
			bool eco = latest.Eco == 1;
			bool mayWake = latest.OnAc == true || latest.GpuTemp.HasValue;
			if (eco || !mayWake)
			{
				gpuStats = new GpuStats(null, null, null, null, null, null);
				if (eco)
				{
					await Task.Run((Action)nvidia.Dispose);
				}
			}
			else if (IsVisible && DateTimeOffset.Now >= nextGpu)
			{
				nextGpu = DateTimeOffset.Now.AddSeconds(3.0);
				gpuStats = await Task.Run((Func<GpuStats>)nvidia.Read);
			}
			TextBlock gpuCaption = GpuCaption;
			string text;
			if (eco)
			{
				text = "Eco · RTX kapalı";
			}
			else
			{
				text = ((!mayWake) ? "RTX uykuda" : "NVIDIA GeForce RTX 4050");
			}
			gpuCaption.Text = text;
			GpuCaption.Foreground = Res(eco ? "Good" : "TextMuted");
			int? cpu = latest.CpuTemp;
			int? gpu = latest.GpuTemp ?? gpuStats.Temperature;
			CpuValue.Text = cpu?.ToString() ?? "—";
			ShowTemp(CpuTempBar, cpu);
			TextBlock cpuUsage = CpuUsage;
			int? cpuUsage2 = sys.CpuUsage;
			cpuUsage.Text = ((!cpuUsage2.HasValue) ? "—" : (cpuUsage2.GetValueOrDefault() + " %"));
			TextBlock cpuClock = CpuClock;
			double? cpuClockGhz = sys.CpuClockGhz;
			string text2;
			if (cpuClockGhz.HasValue)
			{
				double g = cpuClockGhz.GetValueOrDefault();
				text2 = $"{g:0.0} GHz";
			}
			else
			{
				text2 = "—";
			}
			cpuClock.Text = text2;
			WinLiveClock.Text = text2;
			ShowWindowsLive(latest.OnAc ?? true);
			GpuValue.Text = gpu?.ToString() ?? "—";
			ShowTemp(GpuTempBar, gpu);
			TextBlock gpuUsage = GpuUsage;
			cpuUsage2 = gpuStats.Usage;
			gpuUsage.Text = ((!cpuUsage2.HasValue) ? "—" : (cpuUsage2.GetValueOrDefault() + " %"));
			TextBlock gpuPower = GpuPower;
			cpuClockGhz = gpuStats.PowerWatts;
			string text3;
			if (cpuClockGhz.HasValue)
			{
				double gp = cpuClockGhz.GetValueOrDefault();
				text3 = $"{gp:0} W";
			}
			else
			{
				text3 = "—";
			}
			gpuPower.Text = text3;
			GpuPowerLive.Text = GpuPower.Text;
			TextBlock gpuClock = GpuClock;
			cpuUsage2 = gpuStats.ClockMhz;
			string text4;
			if (cpuUsage2.HasValue)
			{
				int gc = cpuUsage2.GetValueOrDefault();
				text4 = $"{(double)gc / 1000.0:0.00} GHz";
			}
			else
			{
				text4 = "—";
			}
			gpuClock.Text = text4;
			GpuClockLive.Text = GpuClock.Text;
			cpuClockGhz = gpuStats.VramUsedGb;
			if (cpuClockGhz.HasValue)
			{
				double vu = cpuClockGhz.GetValueOrDefault();
				cpuClockGhz = gpuStats.VramTotalGb;
				if (cpuClockGhz.HasValue)
				{
					double vt = cpuClockGhz.GetValueOrDefault();
					VramValue.Text = $"{vu:0.0} / {vt:0.0} GB · {100.0 * vu / vt:0} %";
					VramBar.Value = vu / vt;
				}
			}
			CpuFan.Text = Rpm(latest.CpuRpm);
			GpuFan.Text = Rpm(latest.GpuRpm);
			CpuFanBar.Value = (double)latest.CpuRpm.GetValueOrDefault() / 6500.0;
			GpuFanBar.Value = (double)latest.GpuRpm.GetValueOrDefault() / 6500.0;
			LiveCpu.Text = ((!cpu.HasValue) ? "—" : (cpu.GetValueOrDefault() + " °C")) + " · " + Rpm(latest.CpuRpm);
			LiveGpu.Text = ((!gpu.HasValue) ? "—" : (gpu.GetValueOrDefault() + " °C")) + " · " + Rpm(latest.GpuRpm);
			CpuEditor.Current = ((double?)cpu) ?? double.NaN;
			GpuEditor.Current = ((double?)gpu) ?? double.NaN;
			BatValue.Text = latest.Battery?.ToString() ?? "—";
			BatBar.Value = (double)latest.Battery.GetValueOrDefault() / 100.0;
			MeterBar batBar = BatBar;
			MainWindow mainWindow = this;
			cpuUsage2 = latest.Battery;
			string key;
			if (!cpuUsage2.HasValue || cpuUsage2.GetValueOrDefault() >= 20)
			{
				cpuUsage2 = latest.Battery;
				key = ((cpuUsage2.HasValue && cpuUsage2.GetValueOrDefault() < 40) ? "Warn" : "Good");
			}
			else
			{
				key = "Bad";
			}
			batBar.Fill = mainWindow.Res(key);
			TextBlock adapterValue = AdapterValue;
			string text5;
			if (latest.OnAc ?? false)
			{
				text5 = "Takılı";
			}
			else
			{
				text5 = (((!latest.OnAc) ?? false) ? "Çıkarılmış" : "—");
			}
			adapterValue.Text = text5;
			AdapterValue.Foreground = Res((latest.OnAc ?? false) ? "Good" : "Text");
			TextBlock rateValue = RateValue;
			cpuClockGhz = sys.BatteryWatts;
			string text6;
			if (cpuClockGhz.HasValue)
			{
				double bw = cpuClockGhz.GetValueOrDefault();
				text6 = $"{bw:+0.0;-0.0;0} W";
			}
			else
			{
				text6 = "—";
			}
			rateValue.Text = text6;
			TextBlock rateValue2 = RateValue;
			MainWindow mainWindow2 = this;
			cpuClockGhz = sys.BatteryWatts;
			string key2;
			if (!cpuClockGhz.HasValue || !(cpuClockGhz.GetValueOrDefault() < 0.0))
			{
				cpuClockGhz = sys.BatteryWatts;
				key2 = ((cpuClockGhz.HasValue && cpuClockGhz.GetValueOrDefault() > 0.0) ? "Good" : "Text");
			}
			else
			{
				key2 = "Warn";
			}
			rateValue2.Foreground = mainWindow2.Res(key2);
			TextBlock remainValue = RemainValue;
			TimeSpan? batteryTime = sys.BatteryTime;
			object text7;
			if (!batteryTime.HasValue)
			{
				text7 = ((latest.OnAc ?? false) ? "Şarjda" : "—");
			}
			else
			{
				TimeSpan rt = batteryTime.GetValueOrDefault();
				text7 = Lang.F("{0} sa {1} dk", (int)rt.TotalHours, rt.Minutes);
			}
			remainValue.Text = (string)text7;
			MemValue.Text = $"{sys.MemUsedGb:0.0} GB / {sys.MemTotalGb:0} GB";
			MemPercent.Text = $"{100.0 * sys.MemUsedGb / Math.Max(1.0, sys.MemTotalGb):0} %";
			MemBar.Value = sys.MemUsedGb / Math.Max(1.0, sys.MemTotalGb);
			DiskValue.Text = $"{sys.DiskUsedGb:0} GB / {sys.DiskTotalGb:0} GB";
			DiskPercent.Text = $"{100.0 * sys.DiskUsedGb / Math.Max(1.0, sys.DiskTotalGb):0} %";
			DiskBar.Value = sys.DiskUsedGb / Math.Max(1.0, sys.DiskTotalGb);
			DeviceLine.Text = $"Ryzen 7 170  •  RTX 4050  •  {Math.Round(sys.MemTotalGb):0} GB RAM";
			History.Push(cpu, gpu, sys.CpuUsage, gpuStats.PowerWatts);
			PushMetrics(cpu, gpu, sys);
			RecordSample(DateTime.Now, sys);
			UpdateStatusList(cpu, gpu);
			ShowCapabilities(capabilities);
			ConflictText.Text = ((conflicts.Length != 0) ? (Lang.T("Şu bileşenler açık; TufControl ayarlarını üstüne yazıp geri okuyarak doğruluyor:") + "\n• " + string.Join("\n• ", conflicts)) : Lang.T("Armoury Crate, ASUSOptimization ve G-Helper kapalı. Ayarlar uygulanabilir."));
			TextBlock capabilityText = CapabilityText;
			string[] array = new string[5];
			InlineArray8<string> buffer = default;
			buffer[0] = Cap("Performans modu", capabilities.Mode);
			buffer[1] = Cap("Fan eğrileri", capabilities.CpuCurve && capabilities.GpuCurve);
			buffer[2] = Cap("CPU SPL", capabilities.Power);
			buffer[3] = Cap("CPU sPPT / fPPT", capabilities.Boost);
			buffer[4] = Cap("GPU boost / sıcaklık hedefi", capabilities.Gpu);
			buffer[5] = Cap("GPU Eco modu", capabilities.Eco);
			buffer[6] = Cap("CPU sıcaklık hedefi (PawnIO)", capabilities.Thermal);
			buffer[7] = Cap("Yönetici yetkisi", StartupTask.IsAdmin);
			array[0] = string.Join("\n", (ReadOnlySpan<string?>)buffer);
			array[1] = "\n\n";
			array[2] = Machine.Model;
			array[3] = " · ";
			array[4] = Machine.Processor;
			capabilityText.Text = string.Concat(array);
			Lang.Apply((DependencyObject)(object)Root);
			if (previousAc.HasValue && latest.OnAc.HasValue && previousAc != latest.OnAc && settings.AutoApply && !readOnly && !autoPaused)
			{
				nextAuto = DateTimeOffset.Now.AddSeconds(8.0);
				retries = 0;
			}
			previousAc = latest.OnAc;
		}
		catch (Exception ex)
		{
			latest = null;
			capabilities = null;
			CpuValue.Text = "—";
			GpuValue.Text = "—";
			SetStatus("İzleme: " + ex.Message, "Bad");
		}
		finally
		{
			gate.Release();
			timer.Interval = TimeSpan.FromSeconds(IsVisible ? 3 : 10);
		}
		static string Cap(string label, bool ok)
		{
			return Lang.T(label) + ": " + Yes(ok);
		}
	}

	private static string Yes(bool b)
	{
		return Lang.T(b ? "var" : "yok");
	}

	private static string Rpm(int? v)
	{
		if (v.HasValue)
		{
			int r = v.GetValueOrDefault();
			return $"{r:N0} rpm";
		}
		return "—";
	}

	private void ShowTemp(MeterBar bar, int? t)
	{
		bar.Value = (double)t.GetValueOrDefault() / 100.0;
		string key;
		if (t.HasValue)
		{
			int valueOrDefault = t.GetValueOrDefault();
			if (valueOrDefault < 60)
			{
				key = "Good";
			}
			else
			{
				key = ((valueOrDefault >= 80) ? "Bad" : "Warn");
			}
		}
		else
		{
			key = "TextMuted";
		}
		bar.Fill = Res(key);
	}

	private void UpdateStatusList(int? cpu, int? gpu)
	{
		int hot = Math.Max(cpu.GetValueOrDefault(), gpu.GetValueOrDefault());
		double rpm = (double)((latest?.CpuRpm).GetValueOrDefault() + (latest?.GpuRpm).GetValueOrDefault()) / 2.0;
		StatusList.ItemsSource = new StatusRow[4]
		{
			Row("Sıcaklık", (hot == 0) ? "—" : ((hot < 70) ? "İyi" : ((hot < 85) ? "Yüksek" : "Kritik")), (hot == 0) ? "TextMuted" : ((hot < 70) ? "Good" : ((hot < 85) ? "Warn" : "Bad"))),
			Row("Gürültü seviyesi", (rpm < 2500.0) ? "Sessiz" : ((rpm < 4500.0) ? "Orta" : "Yüksek"), (rpm < 2500.0) ? "Good" : ((rpm < 4500.0) ? "Warn" : "Bad")),
			Row("Kontrol çakışması", (conflicts.Length == 0) ? "Yok" : "Var", (conflicts.Length == 0) ? "Good" : "Warn"),
			Row("Donanım koruması", "Etkin", "Good")
		};
		StatusRow Row(string name, string value, string key)
		{
			return new StatusRow(Lang.T(name), Lang.T(value), Res(key));
		}
	}

	private void MinimizeClick(object sender, RoutedEventArgs e)
	{
		WindowState = WindowState.Minimized;
	}

	private void MaximizeClick(object sender, RoutedEventArgs e)
	{
		WindowState = ((WindowState != WindowState.Maximized) ? WindowState.Maximized : WindowState.Normal);
	}

	private void CloseClick(object sender, RoutedEventArgs e)
	{
		Close();
	}

	private async void ExternalStdClick(object sender, RoutedEventArgs e)
	{
		if (readOnly)
		{
			ExternalStd.IsChecked = settings.ExternalStandard;
			RecordHistoryBox.IsChecked = settings.RecordHistory;
			BootEarlyBox.IsChecked = settings.BootEarly;
			SetStatus("Salt okunur oturum: ayar kaydedilmez.", "Warn");
			return;
		}
		try
		{
			Settings candidate = Copy(settings);
			candidate.ExternalStandard = ExternalStd.IsChecked == true;
			store.Save(candidate);
			settings = candidate;
			SetStatus("Kaydedildi.", "Good");
			Profile? profile = requested;
			if (profile != null && profile.GpuMode == 2 && externalDisplay)
			{
				await ApplyAsync(requested.Clone());
			}
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}

	private async void RefreshClick(object sender, RoutedEventArgs e)
	{
		await RefreshAsync();
	}

	public async void Quit()
	{
		quitting = true;
		autoPaused = true;
		timer.Stop();
		EndSegment("exit");
		SystemEvents.PowerModeChanged -= PowerEvent;
		await gate.WaitAsync();
		tray.Visible = false;
		tray.Dispose();
		hardware.Dispose();
		thermal.Dispose();
		nvidia.Dispose();
		system.Dispose();
		gate.Release();
		System.Windows.Application.Current.Shutdown();
	}

	public void EmergencyPause()
	{
		autoPaused = true;
		nextAuto = DateTimeOffset.MaxValue;
		timer.Stop();
		SetStatus("Beklenmeyen hata nedeniyle otomatik işlemler durduruldu.", "Bad");
	}
}
