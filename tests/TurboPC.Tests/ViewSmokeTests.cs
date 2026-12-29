using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using TurboPC.Views;
using Xunit;

namespace TurboPC.Tests;

/// <summary>
/// Costruisce le pagine nuove con il tema vero, senza mostrarle e senza chiamare OnShown (niente misure, niente file):
/// una risorsa XAML mancante o un errore nel costruttore farebbe fallire il test.
/// </summary>
public class ViewSmokeTests
{
	private static void RunSta(Action action)
	{
		ExceptionDispatchInfo? error = null;
		var t = new Thread(() =>
		{
			try
			{
				if (Application.Current == null)
				{
					var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
					app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/TurboPC;component/themes/theme.xaml") });
				}
				action();
			}
			catch (Exception ex)
			{
				error = ExceptionDispatchInfo.Capture(ex);
			}
		});
		t.SetApartmentState(ApartmentState.STA);
		t.Start();
		t.Join();
		error?.Throw();
	}

	[Fact]
	public void Le_pagine_nuove_si_costruiscono_con_il_tema()
	{
		RunSta(() =>
		{
			Assert.NotNull(new SlowdownView());
			Assert.NotNull(new FpsCompareView());
			Assert.NotNull(new GameProfilesView());
			Assert.NotNull(new SettingsView());
			Assert.NotNull(new HistoryView());
			Assert.NotNull(new LabView());
			Assert.NotNull(new ManageView());
			Assert.NotNull(new BenchmarkView());
			Assert.NotNull(new DriversView());
			var panel = new CapturePanel { Title = "Prima", Hint = "file prima" };
			Assert.Equal("file prima", panel.Hint);
			Assert.Equal("Prima", panel.Title);
		});
	}
}
