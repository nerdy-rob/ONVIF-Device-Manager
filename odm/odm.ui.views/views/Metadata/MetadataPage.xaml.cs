using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Reactive.Disposables;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace odm.ui.views {
	/// <summary>
	/// Shows a metadata stream or the events of a device: whether it works, what is going on now, the events and the topics.
	/// </summary>
	public partial class MetadataPage : UserControl {
		public const int MaxEvents = 1000;
		//documents handled per tick, so that a busy stream can't freeze the window
		const int maxPerTick = 50;

		readonly ObservableCollection<MetadataEvent> events = new ObservableCollection<MetadataEvent>();
		readonly ObservableCollection<TopicRow> topics = new ObservableCollection<TopicRow>();
		readonly Queue<MetadataEvent> held = new Queue<MetadataEvent>();
		readonly DateTime started = DateTime.UtcNow;
		IEventSource source;
		int activeVersion;
		string error;
		bool paused;
		bool sceneSeen;

		public MetadataPage() {
			InitializeComponent();
			eventList.ItemsSource = events;
			CollectionViewSource.GetDefaultView(events).Filter = e => EventSearch.Matches((MetadataEvent)e, searchBox.Text);
			topicsList.ItemsSource = topics;
			ShowActive(new ActiveEvent[0]);
			ShowHealth();
			ShowEmptyText();
			showScene.Click += (s, e) => ShowEmptyText();
		}

		/// <summary>Adds a page with settings of the stream.</summary>
		public void SetSettings(FrameworkElement content, string header = "Stream settings") {
			settingsTab.Header = header;
			settingsTab.Content = content;
			settingsTab.Visibility = Visibility.Visible;
		}

		/// <summary>Says that there will be no stream, and why.</summary>
		public void ShowError(string message) {
			error = message;
			ShowHealth();
		}

		/// <summary>Shows what arrives. Dispose the result to stop.</summary>
		public IDisposable Show(MetadataFeed feed) {
			return Show(new FeedEvents(feed, started));
		}

		/// <summary>Shows the events of a device, which has no scene descriptions among them. Dispose the result to stop.</summary>
		public IDisposable Show(DeviceEvents deviceEvents) {
			showScene.Visibility = Visibility.Collapsed;
			return Show(deviceEvents.Read());
		}

		/// <summary>The user wants to try again after a failure.</summary>
		public event EventHandler Retry;

		IDisposable Show(IEventSource eventSource) {
			source = eventSource;
			activeVersion = -1;
			Update();
			var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (s, e) => Update(), Dispatcher);
			timer.Start();
			return Disposable.Create(timer.Stop);
		}

		void Update() {
			foreach (var e in source.Take(maxPerTick)) {
				if (e.IsEvent || showScene.IsChecked == true) {
					Add(e);
				} else {
					sceneSeen = true;
				}
			}
			if (activeVersion != source.Active.Version) {
				activeVersion = source.Active.Version;
				ShowActive(source.Active.Items);
			}
			ShowHealth();
			ShowPauseButton();
			ShowEmptyText();
			UpdateTopics(source.Monitor.GetTopics());
		}

		void Add(MetadataEvent e) {
			if (paused) {
				held.Enqueue(e);
				if (held.Count > MaxEvents) {
					held.Dequeue();
				}
				return;
			}
			//the newest comes first
			events.Insert(0, e);
			if (events.Count > MaxEvents) {
				events.RemoveAt(MaxEvents);
			}
		}

		void ShowHealth() {
			var now = DateTime.UtcNow;
			var health = source == null || error != null ? MetadataHealth.Of(started, null, now, error) : source.GetHealth(now);
			healthText.Text = health.Headline;
			healthHint.Text = health.Hint;
			healthHint.Visibility = health.Hint == "" ? Visibility.Collapsed : Visibility.Visible;
			counts.Text = source == null ? "" : source.CountsText;
			counts.Visibility = counts.Text == "" ? Visibility.Collapsed : Visibility.Visible;
			retryButton.Visibility = source != null && source.HasFailed && Retry != null ? Visibility.Visible : Visibility.Collapsed;
			healthDot.SetResourceReference(Shape.FillProperty,
				health.State == MetadataHealthState.Receiving ? "StatusOnline" :
				health.State == MetadataHealthState.Problem ? "StatusOffline" : "StatusUnknown");
		}

		void ShowActive(ActiveEvent[] items) {
			activeList.ItemsSource = items;
			activeHeader.Text = items.Length == 0 ? "Active now" : "Active now (" + items.Length + ")";
			nothingActive.Visibility = items.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
		}

		void ShowPauseButton() {
			var text = !paused ? "Pause" : held.Count == 0 ? "Resume" : "Resume (" + held.Count + " new)";
			if (!text.Equals(pauseButton.Content)) {
				pauseButton.Content = text;
			}
		}

		void ShowEmptyText() {
			var shown = eventList.Items.Count;
			exportButton.IsEnabled = shown > 0;
			noEvents.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
			noEvents.Text = events.Count > 0
				? "None of the " + events.Count + " events in the list matches the search."
				: sceneSeen && showScene.IsChecked != true
				? "No events yet. The camera is sending scene or PTZ data: tick the box above to see it."
				: "No events yet.";
		}

		//topics are only ever added at the end, so rows and topics have the same positions
		void UpdateTopics(TopicSummary[] summaries) {
			for (var i = 0; i < summaries.Length; ++i) {
				if (i == topics.Count) {
					topics.Add(new TopicRow(summaries[i]));
				} else {
					topics[i].Update(summaries[i]);
				}
			}
		}

		void Pause_Click(object sender, RoutedEventArgs e) {
			paused = !paused;
			while (!paused && held.Count > 0) {
				Add(held.Dequeue());
			}
			ShowPauseButton();
			ShowEmptyText();
		}

		void Clear_Click(object sender, RoutedEventArgs e) {
			events.Clear();
			held.Clear();
			if (source != null) {
				source.Clear();
			}
			ShowPauseButton();
			ShowEmptyText();
		}

		void Export_Click(object sender, RoutedEventArgs e) {
			//the list goes on changing while the window is open. In a file the oldest comes first.
			var shown = eventList.Items.Cast<MetadataEvent>().Reverse().ToArray();
			var dialog = new SaveFileDialog {
				Title = "Export events",
				FileName = "events " + DateTime.Now.ToString("yyyy-MM-dd HHmm"),
				DefaultExt = ".csv",
				Filter = "Table for a spreadsheet (*.csv)|*.csv|Text with the full XML (*.txt)|*.txt"
			};
			if (dialog.ShowDialog(Window.GetWindow(this)) != true) {
				return;
			}
			try {
				EventExport.Save(dialog.FileName, shown);
			} catch (Exception err) {
				MessageBox.Show(Window.GetWindow(this), "The events could not be saved.\n\n" + err.Message, "OnvifLens", MessageBoxButton.OK, MessageBoxImage.Error);
			}
		}

		void Search_TextChanged(object sender, TextChangedEventArgs e) {
			//(Items.Refresh only draws the same lines again)
			CollectionViewSource.GetDefaultView(events).Refresh();
			clearSearchButton.Visibility = searchBox.Text == "" ? Visibility.Collapsed : Visibility.Visible;
			ShowEmptyText();
		}

		void ClearSearch_Click(object sender, RoutedEventArgs e) {
			searchBox.Clear();
			searchBox.Focus();
		}

		void Retry_Click(object sender, RoutedEventArgs e) {
			if (Retry != null) {
				Retry(this, EventArgs.Empty);
			}
		}

		void CloseDetails_Click(object sender, RoutedEventArgs e) {
			eventList.SelectedItem = null;
		}

		void Events_SelectionChanged(object sender, SelectionChangedEventArgs e) {
			var selected = eventList.SelectedItem as MetadataEvent;
			details.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
			detailsTitle.Text = selected == null ? "" : selected.Topic != "" ? selected.Topic : selected.Name;
			detailsText.Text = selected == null ? "" : selected.Xml;
		}

		public class TopicRow : INotifyPropertyChanged {
			TopicSummary summary;

			public TopicRow(TopicSummary summary) {
				this.summary = summary;
			}

			public string Topic { get { return summary.Topic; } }
			public string Source { get { return summary.Source; } }
			public int Count { get { return summary.Count; } }
			public string LastReceived { get { return summary.LastReceived.ToLocalTime().ToString("HH:mm:ss"); } }
			public string Operation { get { return summary.Operation; } }
			public string LastValues { get { return summary.LastValues; } }

			public void Update(TopicSummary newSummary) {
				if (newSummary.Count == summary.Count) {
					return;
				}
				summary = newSummary;
				if (PropertyChanged != null) {
					//an empty name stands for all properties
					PropertyChanged(this, new PropertyChangedEventArgs(""));
				}
			}

			public event PropertyChangedEventHandler PropertyChanged;
		}
	}
}
