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

// Advice page: analyse recorded history and apply suggested profile changes.
public partial class MainWindow
{
	private TimeSpan AdviceSpan
	{
		get
		{
			if (AdvDay.IsChecked != true)
			{
				if (AdvMonth.IsChecked != true)
				{
					return TimeSpan.FromDays(7);
				}
				return TimeSpan.FromDays(30);
			}
			return TimeSpan.FromDays(1);
		}
	}

	private async void RefreshAdvice()
	{
		if (history == null || AdviceStack == null)
		{
			return;
		}
		int run = ++adviceRun;
		TimeSpan span = AdviceSpan;
		string folder = history.Folder;
		Settings current = settings;
		AdvisorReport report;
		try
		{
			report = await Task.Run(() => Advisor.Analyze(HistoryReader.Load(folder, DateTime.Now - span), current));
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
			return;
		}
		if (run == adviceRun)
		{
			adviceReport = report;
			RenderAdvice(report);
		}
	}

	private void AdviceRangeChanged(object sender, RoutedEventArgs e)
	{
		if (IsLoaded)
		{
			RefreshAdvice();
		}
	}

	private void AdviceRefreshClick(object sender, RoutedEventArgs e)
	{
		RefreshAdvice();
	}

	private static string Dur(double hours)
	{
		int m = (int)Math.Round(hours * 60.0);
		return Lang.F("{0} sa {1} dk", m / 60, m % 60);
	}

	private void RenderAdvice(AdvisorReport r)
	{
		AdvHours.Text = Dur(r.Hours);
		AdvBattery.Text = Dur(r.BatteryHours);
		TextBlock advDraw = AdvDraw;
		double? avgBatteryDrawW = r.AvgBatteryDrawW;
		string text;
		if (avgBatteryDrawW.HasValue)
		{
			double w = avgBatteryDrawW.GetValueOrDefault();
			text = $"{w:0.0} W";
		}
		else
		{
			text = "—";
		}
		advDraw.Text = text;
		AdvRows.Text = r.Rows.ToString("N0");
		bool off = !settings.RecordHistory;
		AdviceNeedData.Visibility = ((r.Enough && !off) ? Visibility.Collapsed : Visibility.Visible);
		AdvNeedText.Text = (off ? Lang.T("Ölçüm geçmişi kapalı. Ayarlar'dan açarsan öneriler için veri toplanır.") : Lang.F("Öneri çıkarabilmek için en az {0} dk kayıt gerekiyor; şimdilik {1} dk var. Uygulama açık kaldıkça kayıt birikir.", 15, (int)Math.Round(r.Hours * 60.0)));
		AdvProgress.Value = Math.Clamp(r.Hours / 0.25, 0.0, 1.0);
		AdviceStack.Children.Clear();
		foreach (Advice a in r.Advice)
		{
			AdviceStack.Children.Add(AdviceCard(a));
		}
		AdviceProfiles.ItemsSource = r.Profiles.Select((ProfileStat p) =>
		{
			string profile = p.Profile;
			string hours = Dur(p.Hours);
			double? avgCpuTemp = p.AvgCpuTemp;
			string cpuTemp;
			if (avgCpuTemp.HasValue)
			{
				double valueOrDefault = avgCpuTemp.GetValueOrDefault();
				cpuTemp = $"{valueOrDefault:0} °C";
			}
			else
			{
				cpuTemp = "—";
			}
			avgCpuTemp = p.AvgCpuLoad;
			string cpuLoad;
			if (avgCpuTemp.HasValue)
			{
				double valueOrDefault2 = avgCpuTemp.GetValueOrDefault();
				cpuLoad = $"{valueOrDefault2:0} %";
			}
			else
			{
				cpuLoad = "—";
			}
			avgCpuTemp = p.AvgCpuFan;
			string fan;
			if (avgCpuTemp.HasValue)
			{
				double valueOrDefault3 = avgCpuTemp.GetValueOrDefault();
				fan = $"{valueOrDefault3:N0} rpm";
			}
			else
			{
				fan = "—";
			}
			avgCpuTemp = p.IdleBatteryDrawW;
			string draw;
			if (avgCpuTemp.HasValue)
			{
				double valueOrDefault4 = avgCpuTemp.GetValueOrDefault();
				draw = $"{valueOrDefault4:0.0} W";
			}
			else
			{
				draw = "—";
			}
			return new ProfileRow(profile, hours, cpuTemp, cpuLoad, fan, draw);
		}).ToList();
		AdvProfilesEmpty.Visibility = ((r.Profiles.Count != 0) ? Visibility.Collapsed : Visibility.Visible);
	}

	private Border AdviceCard(Advice a)
	{
		string accentKey = a.Kind switch
		{
			AdviceKind.Warn => "Warn", 
			AdviceKind.Good => "Good", 
			_ => "Accent", 
		};
		string icon = a.Kind switch
		{
			AdviceKind.Warn => "\ue7ba", 
			AdviceKind.Good => "\ue73e", 
			_ => "\ue82f", 
		};
		System.Windows.Media.Brush accent = (System.Windows.Media.Brush)FindResource(accentKey);
		Border tile = new Border
		{
			Width = 42.0,
			Height = 42.0,
			CornerRadius = new CornerRadius(2.0),
			Background = Ink.Alpha(accent, 38),
			VerticalAlignment = VerticalAlignment.Top
		};
		tile.Child = new TextBlock
		{
			Text = icon,
			FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"),
			FontSize = 18.0,
			Foreground = accent,
			HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center
		};
		StackPanel body = new StackPanel
		{
			Margin = new Thickness(16.0, 0.0, 0.0, 0.0)
		};
		body.Children.Add(new TextBlock
		{
			Text = Lang.F(a.Title, a.Args),
			Style = (Style)FindResource("CardHead"),
			TextWrapping = TextWrapping.Wrap
		});
		body.Children.Add(new TextBlock
		{
			Text = Lang.F(a.Why, a.Args),
			Style = (Style)FindResource("T.Body"),
			FontSize = 12.5,
			Margin = new Thickness(0.0, 6.0, 0.0, 0.0)
		});
		StackPanel fix = new StackPanel
		{
			Orientation = System.Windows.Controls.Orientation.Horizontal,
			Margin = new Thickness(0.0, 8.0, 0.0, 0.0)
		};
		fix.Children.Add(new TextBlock
		{
			Text = "\ue76c",
			FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"),
			FontSize = 11.0,
			Foreground = accent,
			VerticalAlignment = VerticalAlignment.Top,
			Margin = new Thickness(0.0, 3.0, 8.0, 0.0)
		});
		fix.Children.Add(new TextBlock
		{
			Text = Lang.F(a.Fix, a.Args),
			FontSize = 12.5,
			FontWeight = FontWeights.SemiBold,
			TextWrapping = TextWrapping.Wrap,
			MaxWidth = 760.0
		});
		body.Children.Add(fix);
		DockPanel row = new DockPanel();
		AdviceAction act = a.Action;
		if ((object)act != null)
		{
			System.Windows.Controls.Button button = new System.Windows.Controls.Button
			{
				Content = Lang.F(act.LabelTemplate, act.LabelArgs),
				Tag = "\ue73e",
				Style = (Style)FindResource("Primary"),
				VerticalAlignment = VerticalAlignment.Center,
				Margin = new Thickness(20.0, 0.0, 0.0, 0.0)
			};
			button.Click += (object _, RoutedEventArgs _) =>
			{
				ApplyAdvice(act);
			};
			DockPanel.SetDock(button, Dock.Right);
			row.Children.Add(button);
		}
		DockPanel.SetDock(tile, Dock.Left);
		row.Children.Add(tile);
		row.Children.Add(body);
		return new Border
		{
			Style = (Style)FindResource("Card"),
			Margin = new Thickness(0.0, 0.0, 0.0, 12.0),
			Padding = new Thickness(20.0, 18.0, 20.0, 18.0),
			Child = row
		};
	}

	private void ApplyAdvice(AdviceAction action)
	{
		if (readOnly)
		{
			SetStatus("Salt okunur oturum: ayar kaydedilmez.", "Warn");
			return;
		}
		if (editDirty)
		{
			SetStatus("Önce Soğutma/Güç sayfasındaki kaydedilmemiş değişiklikleri kaydet ya da geri al.", "Warn");
			return;
		}
		try
		{
			Settings candidate = Advisor.Apply(settings, action);
			store.Save(candidate);
			settings = candidate;
			FillPickers();
			LoadProfile();
			RefreshHeader();
			Log(Lang.F("Öneri uygulandı: {0} profili güncellendi.", action.Profile));
			SetStatus(Lang.F("{0} profili güncellendi. Donanıma göndermek için profili uygula.", action.Profile), "Good");
			RefreshAdvice();
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}
}
