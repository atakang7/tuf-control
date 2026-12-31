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

// Metric history: segment accounting, per-profile stats and the on-disk log.
public partial class MainWindow
{
	private void InitHistory()
	{
		history = new MetricLog(System.IO.Path.Combine(store.DirectoryPath, "history"));
		if (!readOnly)
		{
			history.Cleanup(DateTime.Now);
		}
		System.Windows.Application.Current.SessionEnding += (object _, SessionEndingCancelEventArgs _) =>
		{
			EndSegment("shutdown");
		};
	}

	private void StartSegment()
	{
		lastCurrent = (lastSample = (segStart = DateTime.Now));
		(string, Metric)[] historyMetrics = HistoryMetrics;
		for (int i = 0; i < historyMetrics.Length; i++)
		{
			historyMetrics[i].Item2.Segment.Reset();
		}
		profileAcc.Clear();
		onBatterySec = 0.0;
		energyWh = 0.0;
	}

	private SegmentSummary Summary(DateTime now, string reason)
	{
		Dictionary<string, MetricSummary> metrics = HistoryMetrics.ToDictionary(((string Key, Metric Metric) x) => x.Key, ((string Key, Metric Metric) x) => new MetricSummary(x.Metric.Unit, x.Metric.Segment.Min, x.Metric.Segment.Avg, x.Metric.Segment.Max, x.Metric.Segment.Count));
		Dictionary<string, ProfileSummary> profiles = profileAcc.ToDictionary((KeyValuePair<string, ProfileAcc> x) => x.Key, (KeyValuePair<string, ProfileAcc> x) => new ProfileSummary(Math.Round(x.Value.Seconds), x.Value.CpuTemp.Avg, x.Value.CpuLoad.Avg, x.Value.CpuFan.Avg, x.Value.BatteryDraw.Avg));
		return new SegmentSummary(segStart, now, reason, Math.Round((now - segStart).TotalSeconds), Math.Round(onBatterySec), (energyWh > 0.0) ? new double?(Math.Round(energyWh, 3)) : ((double?)null), metrics, profiles);
	}

	private void EndSegment(string reason)
	{
		if (!readOnly && history != null && settings.RecordHistory && mCpuTemp.Segment.Count >= 3)
		{
			history.WriteSegment(Summary(DateTime.Now, reason));
		}
	}

	private void RecordSample(DateTime now, SystemStats sys)
	{
		double dt = Math.Clamp((now - lastSample).TotalSeconds, 0.0, 10.0);
		lastSample = now;
		string profile = applied?.Name ?? "(firmware)";
		if (!this.profileAcc.TryGetValue(profile, out ProfileAcc acc))
		{
			acc = (this.profileAcc[profile] = new ProfileAcc());
		}
		acc.Seconds += dt;
		double? last = mCpuTemp.Last;
		if (last.HasValue)
		{
			double t = last.GetValueOrDefault();
			acc.CpuTemp.Add(t);
		}
		last = mCpuLoad.Last;
		if (last.HasValue)
		{
			double l = last.GetValueOrDefault();
			acc.CpuLoad.Add(l);
		}
		last = mCpuFan.Last;
		if (last.HasValue)
		{
			double f = last.GetValueOrDefault();
			acc.CpuFan.Add(f);
		}
		Snapshot? snapshot = latest;
		if ((object)snapshot != null && snapshot.OnAc == false)
		{
			onBatterySec += dt;
			last = sys.SystemDraw;
			if (last.HasValue)
			{
				double w = last.GetValueOrDefault();
				acc.BatteryDraw.Add(w);
				energyWh += w * dt / 3600.0;
			}
		}
		if (!readOnly && settings.RecordHistory)
		{
			double?[] values = HistoryMetrics.Select(((string Key, Metric Metric) x) => x.Metric.Last).Append(latest?.Battery).ToArray();
			history.Row(now, profile, latest?.OnAc, values);
			if ((now - lastCurrent).TotalSeconds >= 60.0)
			{
				lastCurrent = now;
				history.WriteCurrent(Summary(now, "running"));
			}
		}
	}

	private void RefreshHistoryInfo()
	{
		if (history != null)
		{
			double mb = (double)history.SizeBytes() / 1048576.0;
			HistorySize.Text = Lang.F("{0} MB kullanılıyor · 30 günden eski ölçümler silinir", mb.ToString("0.0"));
		}
	}

	private void RecordHistoryClick(object sender, RoutedEventArgs e)
	{
		if (readOnly)
		{
			RecordHistoryBox.IsChecked = settings.RecordHistory;
			SetStatus("Salt okunur oturum: ayar kaydedilmez.", "Warn");
			return;
		}
		try
		{
			Settings candidate = Copy(settings);
			candidate.RecordHistory = RecordHistoryBox.IsChecked == true;
			store.Save(candidate);
			settings = candidate;
			SetStatus("Kaydedildi.", "Good");
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}

	private void OpenHistory(object sender, RoutedEventArgs e)
	{
		try
		{
			Directory.CreateDirectory(history.Folder);
			Process.Start(new ProcessStartInfo("explorer.exe", history.Folder)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			SetStatus(ex.Message, "Bad");
		}
	}
}
