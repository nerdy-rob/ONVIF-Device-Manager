using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Reactive.Disposables;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace odm.ui.views {
	/// <summary>
	/// Shows a metadata stream: whether it works, what is going on now, the events and the topics.
	/// </summary>
	public partial class MetadataPage : UserControl {
		public const int MaxEvents = 1000;
		//documents handled per tick, so that a busy stream can't freeze the window
		const int maxPerTick = 50;

		readonly ObservableCollection<MetadataEvent> events = new ObservableCollection<MetadataEvent>();
		readonly ObservableCollection<TopicRow> topics = new ObservableCollection<TopicRow>();
		readonly Queue<MetadataEvent> held = new Queue<MetadataEvent>();
		readonly ActiveEvents active = new ActiveEvents();
		readonly DateTime started = DateTime.UtcNow;
		string error;
		bool paused;
		bool sceneSeen;

		public MetadataPage() {
			InitializeComponent();
			eventList.ItemsSource = events;
			topicsList.ItemsSource = topics;
			ShowActive();
			ShowHealth(null);
			ShowEmptyText();
			showScene.Click += (s, e) => ShowEmptyText();
		}

		/// <summary>Adds a page with settings of the stream.</summary>
		public void SetSettings(FrameworkElement content) {
			settingsTab.Content = content;
			settingsTab.Visibility = Visibility.Visible;
		}

		/// <summary>Says that there will be no stream, and why.</summary>
		public void ShowError(string message) {
			error = message;
			ShowHealth(null);
		}

		/// <summary>Shows what arrives. Dispose the result to stop.</summary>
		public IDisposable Show(MetadataFeed feed) {
			Update(feed);
			var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (s, e) => Update(feed), Dispatcher);
			timer.Start();
			return Disposable.Create(timer.Stop);
		}

		void Update(MetadataFeed feed) {
			var now = DateTime.UtcNow;
			var activeChanged = false;
			foreach (var e in feed.TakePending(maxPerTick).SelectMany(xml => MetadataEventReader.Read(xml, now))) {
				activeChanged |= active.Update(e);
				if (e.IsEvent || showScene.IsChecked == true) {
					Add(e);
				} else {
					sceneSeen = true;
				}
			}
			if (activeChanged) {
				ShowActive();
			}
			ShowHealth(feed);
			ShowPauseButton();
			ShowEmptyText();
			UpdateTopics(feed.Monitor.GetTopics());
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

		void ShowHealth(MetadataFeed feed) {
			var health = MetadataHealth.Of(started, feed == null ? null : feed.Monitor.LastReceived, DateTime.UtcNow, error);
			healthText.Text = health.Headline;
			healthHint.Text = health.Hint;
			healthHint.Visibility = health.Hint == "" ? Visibility.Collapsed : Visibility.Visible;
			counts.Text = feed == null ? "" : feed.StatusText;
			counts.Visibility = feed == null || feed.Monitor.Received == 0 && feed.Monitor.PacketLoss + feed.Monitor.TooLarge == 0 ? Visibility.Collapsed : Visibility.Visible;
			healthDot.SetResourceReference(Shape.FillProperty,
				health.State == MetadataHealthState.Receiving ? "StatusOnline" :
				health.State == MetadataHealthState.Problem ? "StatusOffline" : "StatusUnknown");
		}

		void ShowActive() {
			var items = active.Items;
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
			noEvents.Visibility = events.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
			noEvents.Text = sceneSeen && showScene.IsChecked != true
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
			ShowPauseButton();
			ShowEmptyText();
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
