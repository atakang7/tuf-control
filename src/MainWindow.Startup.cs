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

// Startup and automation settings: run at sign-in, auto-switching, elevation.
public partial class MainWindow
{
	private void RefreshStartup()
	{
		string status = StartupTask.Status();
		StartupState.Text = Lang.T(status);
		StartupToggle.IsChecked = status.StartsWith("Oturum açılışında etkin");
	}

	private void StartupToggled(object sender, RoutedEventArgs e)
	{
		if (readOnly)
		{
			RefreshStartup();
			return;
		}
		try
		{
			if (StartupToggle.IsChecked == true)
			{
				StartupTask.Enable();
				Log("TUF Control Windows ile başlayacak.");
			}
			else
			{
				StartupTask.Disable();
				Log("Windows ile başlatma kapatıldı.");
			}
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
		RefreshStartup();
	}

	private void AutoSettingChanged(object sender, RoutedEventArgs e)
	{
		if (!loading)
		{
			SaveAutoSettings();
		}
	}

	private void FillStartupChoices()
	{
		bool was = loading;
		loading = true;
		List<StartupChoice> items = new List<StartupChoice>
		{
			new StartupChoice("firmware", "", Lang.T("Bilgisayarın kendi ayarı (hiçbir şey uygulanmaz)")),
			new StartupChoice("auto", "", Lang.T("Priz / batarya profilim (otomatik)")),
			new StartupChoice("last", "", Lang.T("En son uyguladığım profil"))
		};
		items.AddRange(settings.Profiles.Select((Profile p) => new StartupChoice("profile", p.Name, Lang.F("Sabit profil: {0}", p.Name))));
		StartupChoiceBox.ItemsSource = items;
		StartupChoiceBox.SelectedItem = items.FirstOrDefault((StartupChoice i) => i.Mode == settings.StartupMode && (i.Mode != "profile" || i.Profile == settings.StartupProfile)) ?? items[1];
		loading = was;
	}

	private void StartupChoiceChanged(object sender, SelectionChangedEventArgs e)
	{
		if (loading || !(StartupChoiceBox.SelectedItem is StartupChoice c))
		{
			return;
		}
		if (readOnly)
		{
			FillStartupChoices();
			SetStatus("Salt okunur oturum: ayar kaydedilmez.", "Warn");
			return;
		}
		try
		{
			Settings candidate = Copy(settings);
			candidate.StartupMode = c.Mode;
			candidate.StartupProfile = c.Profile;
			candidate.Validate();
			store.Save(candidate);
			settings = candidate;
			SetStatus("Kaydedildi.", "Good");
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}

	private void SaveAutoSettings()
	{
		if (readOnly)
		{
			SetStatus("Salt okunur oturum: ayar kaydedilmez.", "Warn");
			return;
		}
		try
		{
			Settings candidate = Copy(settings);
			candidate.AcProfile = AcPicker.SelectedItem?.ToString() ?? candidate.AcProfile;
			candidate.BatteryProfile = BatteryPicker.SelectedItem?.ToString() ?? candidate.BatteryProfile;
			candidate.AutoApply = AutoApply.IsChecked == true;
			candidate.AppRules = (from r in rules
				where r.Profile.Length > 0
				select r.Clone()).ToList();
			candidate.Validate();
			store.Save(candidate);
			settings = candidate;
			autoProfile = null;
			autoStable = 0;
			if (settings.AutoApply)
			{
				autoPaused = false;
				retries = 0;
			}
			RefreshHeader();
			SetStatus(settings.AutoApply ? Lang.F("Kaydedildi · prizde {0}, bataryada {1}.", settings.AcProfile, settings.BatteryProfile) : "Kaydedildi · otomatik geçiş kapalı.", "Good");
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}

	private void Elevate(object sender, RoutedEventArgs e)
	{
		if (readOnly)
		{
			return;
		}
		if (StartupTask.IsAdmin)
		{
			SetStatus("Uygulama zaten yönetici yetkisiyle çalışıyor.", "Good");
			return;
		}
		try
		{
			Process.Start(new ProcessStartInfo(Environment.ProcessPath, "--wait-instance")
			{
				UseShellExecute = true,
				Verb = "runas"
			});
			Quit();
		}
		catch (Exception ex)
		{
			SetStatus("Yönetici oturumu açılmadı: " + ex.Message, "Bad");
		}
	}
}
