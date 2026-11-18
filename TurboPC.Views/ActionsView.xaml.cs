using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Threading;
using TurboPC.Core;

namespace TurboPC.Views;

public partial class ActionsView : UserControl, IComponentConnector, IStyleConnector
{
	private readonly string _title;

	private bool _busy;

	public ActionsView(string title, string subtitle, List<ActionItem> actions)
	{
		InitializeComponent();
		_title = title;
		TitleText.Text = title;
		SubText.Text = subtitle;
		ItemsList.ItemsSource = actions;
	}

	private void Log(string line)
	{
		((DispatcherObject)this).Dispatcher.InvokeAsync((Action)(() =>
		{
			OutputBox.AppendText(line + Environment.NewLine);
			OutputBox.ScrollToEnd();
		}));
	}

	private async void Run_Click(object sender, RoutedEventArgs e)
	{
		if (!(sender is Button { DataContext: var dataContext } button) || !(dataContext is ActionItem action))
		{
			return;
		}
		if (_busy)
		{
			MessageBox.Show("C'è già un'operazione in corso: attendi che finisca.", _title, MessageBoxButton.OK, MessageBoxImage.Asterisk);
		}
		else
		{
			if (action.Confirm != null && MessageBox.Show(action.Confirm, action.Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
			{
				return;
			}
			_busy = true;
			button.IsEnabled = false;
			if (!action.IsQuick)
			{
				OutputBox.Clear();
				OutputTitle.Text = action.Title + " — in corso…";
				OutputPanel.Visibility = Visibility.Visible;
			}
			try
			{
				await action.Run(Log);
				if (!action.IsQuick)
				{
					OutputTitle.Text = action.Title + " — terminato";
					History.Add(_title, "Eseguito: " + action.Title);
				}
			}
			catch (Exception ex)
			{
				if (action.IsQuick)
				{
					MessageBox.Show(ex.Message, action.Title, MessageBoxButton.OK, MessageBoxImage.Asterisk);
					return;
				}
				Log("Errore: " + ex.Message);
				OutputTitle.Text = action.Title + " — non riuscito";
			}
			finally
			{
				_busy = false;
				button.IsEnabled = true;
			}
		}
	}

	private void CloseOutput_Click(object sender, RoutedEventArgs e)
	{
		if (!_busy)
		{
			OutputPanel.Visibility = Visibility.Collapsed;
		}
	}
}
