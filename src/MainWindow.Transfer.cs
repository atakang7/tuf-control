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

// Import/export of profiles and the diagnostics bundle.
public partial class MainWindow
{
	private void ExportProfiles(object sender, RoutedEventArgs e)
	{
		Microsoft.Win32.SaveFileDialog d = new Microsoft.Win32.SaveFileDialog
		{
			FileName = "TufControl-profiller.json",
			Filter = "JSON|*.json"
		};
		if (d.ShowDialog() != true)
		{
			return;
		}
		try
		{
			File.WriteAllText(d.FileName, JsonSerializer.Serialize(settings, new JsonSerializerOptions
			{
				WriteIndented = true
			}));
			Log("Profiller dışa aktarıldı.");
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}

	private void ImportProfiles(object sender, RoutedEventArgs e)
	{
		if (readOnly)
		{
			return;
		}
		Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog
		{
			Filter = "JSON|*.json"
		};
		if (d.ShowDialog() != true)
		{
			return;
		}
		try
		{
			if (new FileInfo(d.FileName).Length > 131072)
			{
				throw new IOException("Profil dosyası çok büyük.");
			}
			Settings imported = JsonSerializer.Deserialize<Settings>(File.ReadAllText(d.FileName)) ?? throw new IOException("Boş dosya.");
			imported.Validate();
			imported.AutoApply = false;
			store.Save(imported);
			settings = imported;
			selected = settings.AcProfile;
			autoPaused = true;
			nextAuto = DateTimeOffset.MaxValue;
			FillPickers();
			LoadProfile();
			Log("Profiller alındı. Otomatik uygulama kapalı.");
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}

	private void ExportDiagnostics(object sender, RoutedEventArgs e)
	{
		Microsoft.Win32.SaveFileDialog d = new Microsoft.Win32.SaveFileDialog
		{
			FileName = "TufControl-tani.json",
			Filter = "JSON|*.json"
		};
		if (d.ShowDialog() != true)
		{
			return;
		}
		try
		{
			File.WriteAllText(d.FileName, JsonSerializer.Serialize(new
			{
				Model = Machine.Model,
				Capabilities = capabilities,
				Snapshot = latest,
				Gpu = gpuStats,
				Conflicts = conflicts,
				Startup = StartupTask.Status(),
				Events = logLines
			}, new JsonSerializerOptions
			{
				WriteIndented = true
			}));
			Log("Tanı raporu dışa aktarıldı.");
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}
}
