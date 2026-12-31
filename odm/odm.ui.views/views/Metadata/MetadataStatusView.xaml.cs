using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reactive.Disposables;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml;

namespace odm.ui.views {
	/// <summary>
	/// Shows the state of a metadata stream: how many documents arrived or were lost, and which topics they had.
	/// </summary>
	public partial class MetadataStatusView : UserControl {
		//documents handed to the page per tick, so that a busy stream can't freeze the window
		const int maxPerTick = 50;

		readonly ObservableCollection<TopicRow> rows = new ObservableCollection<TopicRow>();

		public MetadataStatusView() {
			InitializeComponent();
			topicsList.ItemsSource = rows;
		}

		/// <summary>Shows the counts only. Dispose the result to stop.</summary>
		public IDisposable Show(MetadataMonitor monitor) {
			return StartTimer(1000, () => status.Text = monitor.StatusText);
		}

		/// <summary>Shows the counts and topics, and hands the documents to the page. Dispose the result to stop.</summary>
		public IDisposable Show(MetadataFeed feed, Action<XmlDocument> showDocument) {
			topicsExpander.Visibility = Visibility.Visible;
			return StartTimer(250, () => {
				feed.TakePending(maxPerTick).ForEach(showDocument);
				status.Text = feed.StatusText;
				UpdateRows(feed.Monitor.GetTopics());
			});
		}

		//topics are only ever added at the end, so rows and topics have the same positions
		void UpdateRows(TopicSummary[] topics) {
			for (var i = 0; i < topics.Length; ++i) {
				if (i == rows.Count) {
					rows.Add(new TopicRow(topics[i]));
				} else {
					rows[i].Update(topics[i]);
				}
			}
		}

		IDisposable StartTimer(int milliseconds, Action action) {
			action();
			var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Background, (s, e) => action(), Dispatcher);
			timer.Start();
			return Disposable.Create(timer.Stop);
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
