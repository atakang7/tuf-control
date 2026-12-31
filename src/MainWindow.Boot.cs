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

// Early-boot apply: adopt the state applied before sign-in and manage that install.
public partial class MainWindow
{
	private void TryAdoptBootState()
	{
		BootState state = BootHandoff.Read(store.DirectoryPath);
		if ((object)state == null)
		{
			return;
		}
		DateTime appStart;
		using (Process self = Process.GetCurrentProcess())
		{
			appStart = self.StartTime.ToUniversalTime();
		}
		if (!BootHandoff.IsFresh(state, appStart))
		{
			return;
		}
		Profile profile = settings.Profiles.FirstOrDefault((Profile p) => p.Name == state.Profile);
		if (profile == null)
		{
			return;
		}
		controller.AssumeMode(state.Mode);
		if (state.ThermalActive)
		{
			int? thermalBaseline = state.ThermalBaseline;
			if (thermalBaseline.HasValue)
			{
				int baseline = thermalBaseline.GetValueOrDefault();
				controller.AssumeThermal(baseline);
			}
		}
		applied = profile.Clone();
		applied.GpuMode = 0;
		requested = profile.Clone();
		pendingName = null;
		if (state.ThermalPending)
		{
			applied.LimitTemperature = false;
			thermalPending = true;
			thermalTries = 0;
			thermalRetryAt = DateTimeOffset.Now.AddSeconds(4.0);
		}
		startupApply = profile.GpuMode != 0;
		bool onAc = SystemInformation.PowerStatus.PowerLineStatus != System.Windows.Forms.PowerLineStatus.Offline;
		autoProfile = settings.Desired(onAc, IsRunning);
		Log(Lang.F("Profil, oturum açılmadan önce uygulanmıştı: {0}.", profile.Name));
	}

	private void SyncBootInstall()
	{
		if (readOnly || !settings.BootEarly || !StartupTask.IsAdmin)
		{
			return;
		}
		Task.Run(() =>
		{
			try
			{
				if (StartupTask.InstallOutdated())
				{
					StartupTask.EnableBoot(store.FilePath);
					((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)(() =>
					{
						Log(Lang.T("Erken başlatma kopyası bu sürümle güncellendi."));
					}), Array.Empty<object>());
				}
			}
			catch (Exception ex)
			{
				Exception ex2 = ex;
				Exception e = ex2;
				((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)(Action)(() =>
				{
					Log(e.Message);
				}), Array.Empty<object>());
			}
		});
	}

	private void RefreshBootInfo()
	{
		if (BootEarlyState != null)
		{
			bool admin = StartupTask.IsAdmin;
			BootEarlyBox.IsEnabled = !readOnly & admin;
			BootState state = BootHandoff.Read(store.DirectoryPath);
			string last = (((object)state == null) ? "" : (" · " + Lang.F("son açılışta uygulanan: {0} ({1})", state.Profile, state.AppliedAt.ToLocalTime().ToString("dd.MM HH:mm:ss"))));
			BootEarlyState.Text = ((!admin) ? Lang.T("Açıp kapatmak için uygulamayı yönetici olarak aç (Windows ile başlat kartındaki düğme).") : (Lang.T(settings.BootEarly ? "Etkin" : "Kapalı") + last));
		}
	}

	private void BootEarlyClick(object sender, RoutedEventArgs e)
	{
		bool on = BootEarlyBox.IsChecked == true;
		if (readOnly)
		{
			BootEarlyBox.IsChecked = settings.BootEarly;
			SetStatus("Salt okunur oturum: ayar kaydedilmez.", "Warn");
			return;
		}
		try
		{
			if (on)
			{
				StartupTask.EnableBoot(store.FilePath);
			}
			else
			{
				StartupTask.DisableBoot();
			}
			Settings candidate = Copy(settings);
			candidate.BootEarly = on;
			store.Save(candidate);
			settings = candidate;
			Log(Lang.T(on ? "Erken başlatma etkinleştirildi." : "Erken başlatma kapatıldı."));
			SetStatus(on ? "Erken başlatma etkin: bir sonraki açılışta profil oturum açılmadan önce uygulanır." : "Erken başlatma kapatıldı.", "Good");
		}
		catch (Exception ex)
		{
			BootEarlyBox.IsChecked = settings.BootEarly;
			SetStatus(ex.Message, "Bad");
		}
		RefreshBootInfo();
	}
}
