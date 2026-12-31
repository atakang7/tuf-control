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

// Cooling/Power editor: load, edit, save, create and delete profiles; fan curve presets.
public partial class MainWindow
{
	private int BaseMode
	{
		get
		{
			if (BaseTurbo.IsChecked != true)
			{
				if (BaseSilent.IsChecked != true)
				{
					return 0;
				}
				return 2;
			}
			return 1;
		}
	}

	// Point the Cooling/Power editor at another profile, unless that would throw away unsaved edits.
	private bool EditProfile(string? name)
	{
		if (name == null || name == selected || editDirty || !settings.Profiles.Any((Profile p) => p.Name == name))
		{
			return false;
		}
		bool was = loading;
		loading = true;
		selected = name;
		ProfilePicker.SelectedItem = name;
		loading = was;
		LoadProfile();
		return true;
	}

	private void UpdateEditState()
	{
		if (EditState == null)
		{
			return;
		}
		string active = ActiveName;
		string key;
		if (active == null)
		{
			EditState.Text = Lang.F("Düzenlenen: {0} · Henüz etkin profil yok. Uygula'ya basınca bu profil etkin olur.", selected);
			key = "TextMuted";
		}
		else if (active == selected)
		{
			EditState.Text = editDirty ? Lang.F("Etkin profil {0} düzenleniyor · kaydedilmemiş değişiklikler Uygula'ya basana kadar donanıma gitmez.", selected) : Lang.F("Etkin profil {0} düzenleniyor · gördüğün değerler şu an donanımda.", selected);
			key = editDirty ? "Warn" : "Good";
		}
		else
		{
			EditState.Text = Lang.F("Düzenlenen: {0} · Şu an etkin: {1}. Buradaki değerler {0} profiline aittir; Uygula'ya basana kadar donanıma gitmez.", selected, active);
			key = "Warn";
		}
		EditStateDot.Fill = Res(key);
	}

	private void Dirty()
	{
		if (!loading)
		{
			editDirty = true;
			SetStatus("Kaydedilmemiş değişiklikler var.", "Warn");
			UpdateSummary();
			UpdateEditState();
		}
	}

	private void OrderPower(Slider changed)
	{
		if (loading || ordering)
		{
			return;
		}
		ordering = true;
		if (changed == PowerSlider)
		{
			if (SlowSlider.Value < PowerSlider.Value)
			{
				SlowSlider.Value = PowerSlider.Value;
			}
			if (FastSlider.Value < SlowSlider.Value)
			{
				FastSlider.Value = SlowSlider.Value;
			}
		}
		else if (changed == SlowSlider)
		{
			if (PowerSlider.Value > SlowSlider.Value)
			{
				PowerSlider.Value = SlowSlider.Value;
			}
			if (FastSlider.Value < SlowSlider.Value)
			{
				FastSlider.Value = SlowSlider.Value;
			}
		}
		else
		{
			if (SlowSlider.Value > FastSlider.Value)
			{
				SlowSlider.Value = FastSlider.Value;
			}
			if (PowerSlider.Value > SlowSlider.Value)
			{
				PowerSlider.Value = SlowSlider.Value;
			}
		}
		ordering = false;
	}

	private void UpdatePowerChart()
	{
		if (PowerChart != null)
		{
			PowerChart.Spl = PowerSlider.Value;
			PowerChart.Slow = SlowSlider.Value;
			PowerChart.Fast = FastSlider.Value;
			PowerChart.SplOn = PowerLimitEnabled.IsChecked == true;
			PowerChart.BoostOn = BoostEnabled.IsChecked == true;
			PowerChart.InvalidateVisual();
		}
	}

	private void LoadProfile()
	{
		bool was = loading;
		loading = true;
		Profile p = settings.Profiles.First((Profile profile) => profile.Name == selected);
		ProfileName.Text = p.Name;
		System.Windows.Controls.RadioButton toggleButton;
		if (p.Mode == 1)
		{
			toggleButton = BaseTurbo;
		}
		else
		{
			toggleButton = ((p.Mode == 2) ? BaseSilent : BaseBalanced);
		}
		toggleButton.IsChecked = true;
		CustomFans.IsChecked = p.CustomFans;
		CpuEditor.Points = p.Cpu;
		GpuEditor.Points = p.Gpu;
		PowerLimitEnabled.IsChecked = p.LimitPower;
		PowerSlider.Value = p.CpuWatts;
		BoostEnabled.IsChecked = p.LimitBoost;
		SlowSlider.Value = p.CpuSlowWatts;
		FastSlider.Value = p.CpuFastWatts;
		GpuEnabled.IsChecked = p.TuneGpu;
		GpuBoostSlider.Value = p.GpuBoostWatts;
		GpuTempEnabled.IsChecked = p.LimitGpuTemp;
		GpuTargetSlider.Value = p.GpuTempTarget;
		System.Windows.Controls.RadioButton toggleButton2;
		if (p.GpuMode == 1)
		{
			toggleButton2 = GpuModeStd;
		}
		else
		{
			toggleButton2 = ((p.GpuMode == 2) ? GpuModeEco : GpuModeKeep);
		}
		toggleButton2.IsChecked = true;
		TempLimitEnabled.IsChecked = p.LimitTemperature;
		TempSlider.Value = p.CpuTarget;
		WinEnabled.IsChecked = p.TuneWindows;
		WinMinSlider.Value = p.MinCpuState;
		WinClockEnabled.IsChecked = p.LimitCpuClock;
		WinClockSlider.Value = p.CpuClockMhz;
		WinBoost.IsChecked = p.CpuBoost;
		WinEppSlider.Value = p.CpuEpp;
		UpdateWindowsCard();
		loading = was;
		editDirty = false;
		UpdatePowerChart();
		UpdateSummary();
		if (Pages != null && IsEditorPage(Pages.SelectedIndex))
		{
			ApplyAccent(p.Mode);
		}
	}

	private Profile ReadEditor()
	{
		return new Profile
		{
			Name = ProfileName.Text.Trim(),
			Mode = BaseMode,
			CustomFans = (CustomFans.IsChecked == true),
			Cpu = CpuEditor.Points,
			Gpu = GpuEditor.Points,
			LimitPower = (PowerLimitEnabled.IsChecked == true),
			CpuWatts = (int)PowerSlider.Value,
			LimitBoost = (BoostEnabled.IsChecked == true),
			CpuSlowWatts = (int)SlowSlider.Value,
			CpuFastWatts = (int)FastSlider.Value,
			TuneGpu = (GpuEnabled.IsChecked == true),
			GpuBoostWatts = (int)GpuBoostSlider.Value,
			LimitGpuTemp = (GpuTempEnabled.IsChecked == true),
			GpuTempTarget = (int)GpuTargetSlider.Value,
			GpuMode = ((GpuModeStd.IsChecked == true) ? 1 : ((GpuModeEco.IsChecked == true) ? 2 : 0)),
			LimitTemperature = (TempLimitEnabled.IsChecked == true),
			CpuTarget = (int)TempSlider.Value,
			TuneWindows = (WinEnabled.IsChecked == true),
			MinCpuState = (int)WinMinSlider.Value,
			LimitCpuClock = (WinClockEnabled.IsChecked == true),
			CpuClockMhz = (int)WinClockSlider.Value,
			CpuBoost = (WinBoost.IsChecked == true),
			CpuEpp = (int)WinEppSlider.Value
		};
	}

	private Profile SaveProfile()
	{
		if (readOnly)
		{
			throw new InvalidOperationException("Salt okunur oturumda kayıt değiştirilemez.");
		}
		Profile p = ReadEditor();
		p.Validate();
		Settings candidate = Copy(settings);
		int index = candidate.Profiles.FindIndex((Profile x) => x.Name == selected);
		candidate.Profiles[index] = p;
		if (candidate.AcProfile == selected)
		{
			candidate.AcProfile = p.Name;
		}
		if (candidate.BatteryProfile == selected)
		{
			candidate.BatteryProfile = p.Name;
		}
		foreach (AppRule item in candidate.AppRules.Where((AppRule r) => r.Profile == selected))
		{
			item.Profile = p.Name;
		}
		if (candidate.StartupProfile == selected)
		{
			candidate.StartupProfile = p.Name;
		}
		if (candidate.LastProfile == selected)
		{
			candidate.LastProfile = p.Name;
		}
		candidate.Validate();
		store.Save(candidate);
		settings = candidate;
		selected = p.Name;
		FillPickers();
		editDirty = false;
		Log(p.Name + " kaydedildi.");
		SetStatus(Lang.F("{0} kaydedildi.", p.Name), "Good");
		return p;
	}

	private void SaveClick(object sender, RoutedEventArgs e)
	{
		try
		{
			SaveProfile();
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}

	private void RevertEdits(object sender, RoutedEventArgs e)
	{
		LoadProfile();
		SetStatus("Değişiklikler geri alındı.", "TextMuted");
	}

	private void ProfileChanged(object sender, SelectionChangedEventArgs e)
	{
		if (!loading && ProfilePicker.SelectedItem is string name && !(name == selected))
		{
			bool discarded = editDirty;
			selected = name;
			LoadProfile();
			RefreshHeader();
			SetStatus(discarded ? (name + " yüklendi; kaydedilmemiş değişiklikler atıldı.") : Lang.F("{0} yüklendi.", name), "TextMuted");
		}
	}

	private void NewProfile(object sender, RoutedEventArgs e)
	{
		if (readOnly)
		{
			return;
		}
		try
		{
			Profile p = ReadEditor();
			p.Validate();
			if (settings.Profiles.Count >= 20)
			{
				throw new IOException("En fazla 20 profil olabilir.");
			}
			int n = 1;
			string name;
			do
			{
				name = "Profil " + n++;
			}
			while (settings.Profiles.Any((Profile x) => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
			p.Name = name;
			Settings candidate = Copy(settings);
			candidate.Profiles.Add(p);
			store.Save(candidate);
			settings = candidate;
			selected = name;
			FillPickers();
			LoadProfile();
			SetStatus(name + " oluşturuldu. Adını değiştirip kaydedebilirsin.", "Good");
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}

	private void DeleteProfile(object sender, RoutedEventArgs e)
	{
		if (readOnly)
		{
			return;
		}
		if (settings.Profiles.Count <= 1)
		{
			SetStatus("En az bir profil kalmalı.", "Warn");
			return;
		}
		Settings candidate = Copy(settings);
		string gone = selected;
		candidate.Profiles.RemoveAll((Profile p) => p.Name == gone);
		string fallback = candidate.Profiles[0].Name;
		if (candidate.AcProfile == gone)
		{
			candidate.AcProfile = fallback;
		}
		if (candidate.BatteryProfile == gone)
		{
			candidate.BatteryProfile = fallback;
		}
		candidate.AppRules.RemoveAll((AppRule r) => r.Profile == gone);
		if (candidate.StartupProfile == gone)
		{
			candidate.StartupProfile = "";
			if (candidate.StartupMode == "profile")
			{
				candidate.StartupMode = "auto";
			}
		}
		if (candidate.LastProfile == gone)
		{
			candidate.LastProfile = "";
		}
		try
		{
			store.Save(candidate);
			settings = candidate;
			selected = fallback;
			FillPickers();
			LoadProfile();
			Log(gone + " silindi; önceki dosya .bak olarak saklandı.");
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}

	private void CurveTab(object sender, RoutedEventArgs e)
	{
		if (GpuEditor != null)
		{
			CpuEditor.Visibility = ((CurveCpu.IsChecked != true) ? Visibility.Collapsed : Visibility.Visible);
			GpuEditor.Visibility = ((CurveGpu.IsChecked != true) ? Visibility.Collapsed : Visibility.Visible);
		}
	}

	private void SetCurves(FanPoint[] curve)
	{
		CpuEditor.Points = curve;
		GpuEditor.Points = curve;
		CustomFans.IsChecked = true;
		Dirty();
	}

	private void SilentCurve(object sender, RoutedEventArgs e)
	{
		SetCurves(SilentPreset);
	}

	private void BalancedCurve(object sender, RoutedEventArgs e)
	{
		SetCurves(Profile.DefaultCurve());
	}

	private void PerformanceCurve(object sender, RoutedEventArgs e)
	{
		SetCurves(PerformancePreset);
	}

	private void FullCurve(object sender, RoutedEventArgs e)
	{
		SetCurves((from p in Profile.DefaultCurve()
			select p with
			{
				Percent = 100
			}).ToArray());
	}
}
