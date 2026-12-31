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

// Per-app profile rules and detection of processes keeping the dGPU busy.
public partial class MainWindow
{
	private string? GpuBusyCheck()
	{
		int[] array = nvidia.ActiveProcesses();
		int? usage = nvidia.Read().Usage;
		SortedSet<string> names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
		if (array == null)
		{
			array = Array.Empty<int>();
		}
		int[] array2 = array;
		foreach (int pid in array2)
		{
			try
			{
				using Process p = Process.GetProcessById(pid);
				if (!GpuServiceProcesses.Contains(p.ProcessName))
				{
					names.Add(p.ProcessName + ".exe");
				}
			}
			catch
			{
			}
		}
		string list = string.Join(", ", names.Take(4)) + ((names.Count > 4) ? $" +{names.Count - 4}" : "");
		if (usage.HasValue)
		{
			int u = usage.GetValueOrDefault();
			if (u > 10)
			{
				if (names.Count <= 0)
				{
					return Lang.F("GPU kullanımı %{0}", u);
				}
				return Lang.F("GPU kullanımı %{0}: {1}", u, list);
			}
		}
		if (names.Count > 0)
		{
			((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)(() =>
			{
				Log(Lang.F("RTX boşta; bağlı uygulamalar dahili GPU'ya taşınıyor: {0}", list));
			}), Array.Empty<object>());
		}
		nvidia.Dispose();
		return null;
	}

	private static bool IsRunning(string name)
	{
		Process[] found = Process.GetProcessesByName(name);
		Process[] array = found;
		for (int i = 0; i < array.Length; i++)
		{
			array[i].Dispose();
		}
		return found.Length != 0;
	}

	private void RefreshRunningApps(object? sender, EventArgs e)
	{
		SortedSet<string> names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
		int session;
		using (Process self = Process.GetCurrentProcess())
		{
			session = self.SessionId;
		}
		Process[] processes = Process.GetProcesses();
		foreach (Process p in processes)
		{
			try
			{
				if (p.MainWindowHandle != IntPtr.Zero && p.SessionId == session && !p.ProcessName.Equals("TufControl", StringComparison.OrdinalIgnoreCase))
				{
					names.Add(p.ProcessName);
				}
			}
			catch
			{
			}
			finally
			{
				p.Dispose();
			}
		}
		RunningApps.ItemsSource = names.ToArray();
	}

	private void AddRuleFor(string process)
	{
		process = System.IO.Path.GetFileNameWithoutExtension(process.Trim());
		if (process.Length == 0)
		{
			SetStatus("Önce bir uygulama seç.", "Warn");
			return;
		}
		if (rules.Any((AppRule r) => r.Process.Equals(process, StringComparison.OrdinalIgnoreCase)))
		{
			SetStatus(process + " için zaten bir kural var.", "Warn");
			return;
		}
		if (rules.Count >= 20)
		{
			SetStatus("En fazla 20 uygulama kuralı olabilir.", "Warn");
			return;
		}
		rules.Add(new AppRule
		{
			Process = process,
			Profile = selected
		});
		SaveAutoSettings();
		SetStatus(process + " kuralı eklendi ve kaydedildi. Yanındaki listeden profilini seçebilirsin.", "Good");
	}

	private void AddRule(object sender, RoutedEventArgs e)
	{
		AddRuleFor((RunningApps.SelectedItem as string) ?? "");
	}

	private void BrowseRule(object sender, RoutedEventArgs e)
	{
		Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog
		{
			Filter = "Uygulama|*.exe",
			Title = "Kural için uygulama seç"
		};
		if (d.ShowDialog() == true)
		{
			AddRuleFor(d.FileName);
		}
	}

	private void RemoveRule(object sender, RoutedEventArgs e)
	{
		if (((FrameworkElement)sender).DataContext is AppRule r)
		{
			rules.Remove(r);
			SaveAutoSettings();
		}
	}
}
