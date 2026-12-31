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

// Monitor page: metric tiles, charts and time-range selection.
public partial class MainWindow
{
	private static System.Windows.Media.Brush Hex(string hex)
	{
		return Ink.Freeze(new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex)));
	}

	private void BuildMonitor()
	{
		mCpuTemp = M("CPU sıcaklığı", "°C", "0", 20.0, 100.0, "#FF8A3D", "CPU'nun anlık sıcaklığı. 60 °C altı serin, 60–80 °C yük altında normal, 80 °C üstü sıcak. Ryzen işlemciler 95 °C'ye kadar dayanacak şekilde tasarlanır; sürekli 90 °C üstü fan eğrisini ya da güç sınırını gözden geçirmen gerektiğini gösterir.");
		mGpuTemp = M("GPU sıcaklığı", "°C", "0", 20.0, 100.0, "#3DD68C", "RTX'in sıcaklığı. 'RTX uykuda' ya da 'Eco' görüyorsan kart kullanılmıyor ve güç çekmiyor; pil için ideal olan budur. Oyunda 65–80 °C normaldir, NVIDIA kartı 87 °C'de yavaşlatır.");
		mCpuLoad = M("CPU kullanımı", "%", "0", 0.0, 100.0, "#4C8DFF", "Tüm çekirdeklerin ortalama yükü. Boşta %0–10 normaldir. Düşük kullanımda yüksek sıcaklık, arka planda bir şeyin çalıştığını ya da fanların yetersiz kaldığını gösterebilir.");
		mGpuLoad = M("GPU kullanımı", "%", "0", 0.0, 100.0, "#A78BFA", "RTX'in ne kadar meşgul olduğu. Oyunda %90 ve üstü normaldir. Masaüstünde %0 olmalı; değilse bir uygulama RTX'i boşuna çalıştırıyordur.");
		mCpuClock = M("CPU saat hızı", "GHz", "0.00", 0.0, 5.0, "#2DD4BF", "İşlemcinin anlık ortalama saat hızı. Boşta düşer, yükte yükselir. Yük altındayken hızın belirgin düşmesi, işlemcinin ısı ya da güç sınırına takıldığını gösterir.");
		mGpuClock = M("GPU saat hızı", "GHz", "0.00", 0.0, 3.0, "#F472B6", "RTX'in grafik çekirdeği saat hızı. Yükte yükselir; oyunda ani düşüşler ısı ya da güç sınırına işaret eder.");
		mGpuPower = M("GPU gücü", "W", "0", 0.0, 120.0, "#C084FC", "RTX'in anlık güç tüketimi. Boşta birkaç watt, oyunda 60–115 W olabilir. Bataryadayken yüksek görmek pili hızla bitirir.");
		mCpuFan = M("CPU fanı", "rpm", "N0", 0.0, 6500.0, "#4CC2FF", "Fanların dakikadaki devri. Yaklaşık 2.500 rpm altı sessiz, 4.500 rpm üstü belirgin gürültülüdür. 0 rpm, fanın eğrine göre durduğu anlamına gelir.");
		mGpuFan = M("GPU fanı", "rpm", "N0", 0.0, 6500.0, "#8B9CFF", "Fanların dakikadaki devri. Yaklaşık 2.500 rpm altı sessiz, 4.500 rpm üstü belirgin gürültülüdür. 0 rpm, fanın eğrine göre durduğu anlamına gelir.");
		mMem = M("Bellek kullanımı", "%", "0", 0.0, 100.0, "#60A5FA", "Kullanılan RAM. Sürekli %85 üstü bilgisayarı yavaşlatır; açık uygulamaları azaltmak yardımcı olur.");
		mBattery = M("Batarya akışı", "W", "+0.0;-0.0;0", -60.0, 60.0, "#F5B83D", "Bataryadan akan güç. Eksi (−) değer, bataryadayken bütün laptopun o anki toplam tüketimidir: ne kadar küçükse pil o kadar uzun gider. Artı (+) değer şarj gücüdür. Prizdeyken toplam tüketim ölçülemez.");
		mVram = M("VRAM kullanımı", "GB", "0.0", 0.0, 6.0, "#34D399", "Ekran kartının belleği. %100'e yaklaşması oyunlarda takılmaya yol açabilir; doku kalitesini düşürmek yardımcı olur.");
		Metric[] array = new Metric[12]
		{
			mCpuTemp, mGpuTemp, mCpuLoad, mGpuLoad, mCpuClock, mGpuClock, mGpuPower, mCpuFan, mGpuFan, mMem,
			mBattery, mVram
		};
		foreach (Metric m in array)
		{
			MonitorGrid.Children.Add(Tile(m));
		}
		array = new Metric[4] { mCpuTemp, mGpuTemp, mCpuLoad, mGpuPower };
		foreach (Metric m2 in array)
		{
			TextBlock text = new TextBlock
			{
				FontSize = 12.0,
				Foreground = Res("TextSec"),
				TextTrimming = TextTrimming.CharacterEllipsis
			};
			DockPanel row = new DockPanel
			{
				Margin = new Thickness(0.0, 0.0, 12.0, 0.0)
			};
			StackPanel head = new StackPanel
			{
				Orientation = System.Windows.Controls.Orientation.Horizontal,
				Margin = new Thickness(0.0, 0.0, 0.0, 3.0)
			};
			head.Children.Add(new System.Windows.Shapes.Rectangle
			{
				Width = 8.0,
				Height = 8.0,
				Fill = m2.Brush,
				VerticalAlignment = VerticalAlignment.Center
			});
			head.Children.Add(new TextBlock
			{
				Text = m2.Name,
				FontSize = 12.0,
				FontWeight = FontWeights.SemiBold,
				Margin = new Thickness(7.0, 0.0, 0.0, 0.0)
			});
			DockPanel.SetDock(head, Dock.Top);
			row.Children.Add(head);
			row.Children.Add(text);
			HistoryStats.Children.Add(row);
			historyStats.Add((m2, text));
		}
		static Metric M(string name, string unit, string fmt, double lo, double hi, string color, string info)
		{
			return new Metric(name, unit, fmt, lo, hi)
			{
				Brush = Hex(color),
				Info = info
			};
		}
	}

	private Border Tile(Metric m)
	{
		TextBlock current = new TextBlock
		{
			FontFamily = (System.Windows.Media.FontFamily)FindResource("DisplayFont"),
			FontSize = 24.0,
			FontWeight = FontWeights.SemiBold,
			Foreground = Res("Text"),
			VerticalAlignment = VerticalAlignment.Center
		};
		DockPanel head = new DockPanel();
		DockPanel.SetDock(current, Dock.Right);
		head.Children.Add(current);
		StackPanel name = new StackPanel
		{
			Orientation = System.Windows.Controls.Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center
		};
		name.Children.Add(new System.Windows.Shapes.Rectangle
		{
			Width = 9.0,
			Height = 9.0,
			Fill = m.Brush,
			VerticalAlignment = VerticalAlignment.Center
		});
		name.Children.Add(new InfoLabel
		{
			Text = m.Name,
			Info = m.Info,
			LabelStyle = TileLabel,
			Margin = new Thickness(9.0, 0.0, 0.0, 0.0)
		});
		head.Children.Add(name);
		MetricChart chart = new MetricChart
		{
			Metric = m,
			Height = 150.0,
			Margin = new Thickness(0.0, 12.0, 0.0, 10.0),
			Window = monitorWindow
		};
		UniformGrid stats = new UniformGrid
		{
			Columns = 3
		};
		TextBlock min = Value();
		TextBlock avg = Value();
		TextBlock max = Value();
		(string, TextBlock)[] array = new (string, TextBlock)[3]
		{
			("Min", min),
			("Ort", avg),
			("Maks", max)
		};
		for (int i = 0; i < array.Length; i++)
		{
			(string, TextBlock) tuple = array[i];
			string label = tuple.Item1;
			TextBlock box = tuple.Item2;
			StackPanel cell = new StackPanel();
			cell.Children.Add(new TextBlock
			{
				Text = label,
				Style = (Style)FindResource("T.Caption")
			});
			cell.Children.Add(box);
			stats.Children.Add(cell);
		}
		StackPanel body = new StackPanel();
		body.Children.Add(head);
		body.Children.Add(chart);
		body.Children.Add(new Border
		{
			Style = (Style)FindResource("Divider"),
			Margin = new Thickness(0.0, 0.0, 0.0, 10.0)
		});
		body.Children.Add(stats);
		TextBlock seg = new TextBlock
		{
			FontSize = 12.0,
			Foreground = Res("TextSec"),
			Margin = new Thickness(0.0, 10.0, 0.0, 0.0),
			TextWrapping = TextWrapping.Wrap
		};
		StackPanel segRow = new StackPanel();
		segRow.Children.Add(new TextBlock
		{
			Text = "Uyanıştan beri",
			Style = (Style)FindResource("T.Caption")
		});
		segRow.Children.Add(seg);
		body.Children.Add(new Border
		{
			Style = (Style)FindResource("Divider"),
			Margin = new Thickness(0.0, 10.0, 0.0, 0.0)
		});
		body.Children.Add(segRow);
		tiles.Add(new MonitorTile(m, chart, current, min, avg, max, seg));
		return new Border
		{
			Style = (Style)FindResource("Card"),
			Margin = new Thickness(8.0, 0.0, 8.0, 16.0),
			Padding = new Thickness(18.0, 16.0, 18.0, 14.0),
			Child = body
		};
		TextBlock Value()
		{
			return new TextBlock
			{
				FontSize = 13.0,
				FontWeight = FontWeights.SemiBold,
				Foreground = Res("Text"),
				Margin = new Thickness(0.0, 2.0, 0.0, 0.0)
			};
		}
	}

	private void PushMetrics(int? cpu, int? gpu, SystemStats sys)
	{
		DateTime now = DateTime.Now;
		mCpuTemp.Push(now, cpu);
		mGpuTemp.Push(now, gpu);
		mCpuLoad.Push(now, sys.CpuUsage);
		mGpuLoad.Push(now, gpuStats.Usage);
		mCpuClock.Push(now, sys.CpuClockGhz);
		mGpuClock.Push(now, (double?)gpuStats.ClockMhz / 1000.0);
		mGpuPower.Push(now, gpuStats.PowerWatts);
		mCpuFan.Push(now, latest?.CpuRpm);
		mGpuFan.Push(now, latest?.GpuRpm);
		mMem.Push(now, 100.0 * sys.MemUsedGb / Math.Max(1.0, sys.MemTotalGb));
		mBattery.Push(now, sys.BatteryWatts);
		mVram.Push(now, gpuStats.VramUsedGb);
		foreach (var historyStat in historyStats)
		{
			Metric m = historyStat.Metric;
			TextBlock item = historyStat.Text;
			MetricStats s = m.Stats(historyWindow, now);
			item.Text = ((s.Count == 0) ? Lang.T("veri yok") : Lang.F("min {0} · ort {1} · maks {2}", N(s.Min), N(s.Avg), m.Show(s.Max)));
			string N(double? v)
			{
				return v?.ToString(m.Format) ?? "—";
			}
		}
		if (Pages.SelectedIndex == 1)
		{
			UpdateMonitor();
		}
	}

	private void UpdateMonitor()
	{
		DateTime now = DateTime.Now;
		TimeSpan up = now - segStart;
		SessionText.Text = Lang.F("Uyanıştan beri {0}  ·  {1} örnek  ·  3 sn aralık", $"{(int)up.TotalHours:00}:{up.Minutes:00}:{up.Seconds:00}", mCpuTemp.Samples.Count);
		foreach (MonitorTile tile in tiles)
		{
			MonitorTile t = tile;
			MetricStats s = t.Metric.Stats(monitorWindow, now);
			t.Current.Text = t.Metric.Show(s.Current);
			t.Min.Text = t.Metric.Show(s.Min);
			t.Avg.Text = t.Metric.Show(s.Avg);
			t.Max.Text = t.Metric.Show(s.Max);
			RunningStats g = t.Metric.Segment;
			t.Seg.Text = ((g.Count == 0) ? "—" : Lang.F("min {0} · ort {1} · maks {2}", N(g.Min), N(g.Avg), t.Metric.Show(g.Max)));
			t.Chart.Window = monitorWindow;
			t.Chart.InvalidateVisual();
			string N(double? v)
			{
				return v?.ToString(t.Metric.Format) ?? "—";
			}
		}
	}

	private void MonitorRange(object sender, RoutedEventArgs e)
	{
		if (Range60 != null)
		{
			monitorWindow = TimeSpan.FromMinutes((sender == Range1) ? 1 : ((sender == Range15) ? 15 : ((sender == Range60) ? 60 : 5)));
			if (tiles.Count > 0)
			{
				UpdateMonitor();
			}
		}
	}

	private void RangeChanged(object sender, SelectionChangedEventArgs e)
	{
		if (History != null)
		{
			SeriesChart seriesChart = History;
			SeriesChart seriesChart2 = History;
			(int, string) tuple = RangePicker.SelectedIndex switch
			{
				0 => (40, "2 dk"), 
				2 => (200, "10 dk"), 
				_ => (120, "6 dk"), 
			};
			seriesChart.Window = tuple.Item1;
			seriesChart2.Span = tuple.Item2;
			historyWindow = TimeSpan.FromMinutes(RangePicker.SelectedIndex switch
			{
				0 => 2, 
				2 => 10, 
				_ => 6, 
			});
		}
	}
}
