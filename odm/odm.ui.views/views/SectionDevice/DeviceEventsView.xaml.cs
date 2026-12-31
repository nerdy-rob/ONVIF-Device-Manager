using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Disposables;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using Microsoft.Practices.Prism.Events;
using Microsoft.Practices.Unity;
using odm.core;
using odm.infra;
using odm.ui.core;
using odm.ui.views;
using onvif.services;
using onvif10_events;
using utils;

namespace odm.ui.controls {
	/// <summary>Shows the events of a device, and lets the user filter them.</summary>
	public partial class DeviceEventsView : BasePropertyControl, IDisposable {
		readonly IUnityContainer container;
		readonly CompositeDisposable disposables = new CompositeDisposable();
		readonly Dictionary<string, string> namespaces = new Dictionary<string, string>();
		DeviceEventsEventArgs evarg;

		public DeviceEventsView(IUnityContainer container) {
			InitializeComponent();
			this.container = container;

			column.CreateBinding(ContentColumn.TitleProperty, LocalTitles.instance, s => s.events);
			btnApplyFilters.CreateBinding(Button.ContentProperty, LocalButtons.instance, s => s.apply);
			root.Children.Remove(filterSettings);
		}

		public void Init(DeviceEventsEventArgs evarg) {
			this.evarg = evarg;
			ShowFilterCount();
			page.Retry += (o, e) => Subscribe();
			disposables.Add(page.Show(evarg.events));

			filterState.Text = "Reading the topics of the device\u2026";
			disposables.Add(evarg.session.GetEventProperties()
				.ObserveOnCurrentDispatcher()
				.Subscribe(ShowFilters, err => {
					dbg.Error(err);
					filterState.Text = "Filters can't be set, because the topics could not be read: " + err.Message;
				}));

			btnApplyFilters.Click += (o, e) => {
				evarg.filters.Clear();
				expressionFilters.filtersList.ForEach(item => evarg.filters.Add(item));
				ShowFilterCount();
				Subscribe();
			};
		}

		void ShowFilters(GetEventPropertiesResponse response) {
			if (response.TopicSet != null && response.TopicSet.Any != null) {
				ExploreNamespaces(response.TopicSet.Any);
			}
			var contentFilters = evarg.filters.Where(f => f.FilterType == FilterExpression.ftype.CONTENT)
				.Select(f => new MessageContentFilter() { dialect = f.Dialect, expression = f.Value, namespaces = f.Namespaces });
			var topicFilters = evarg.filters.Where(f => f.FilterType == FilterExpression.ftype.TOPIC)
				.Select(f => new TopicExpressionFilter() { dialect = f.Dialect, expression = f.Value, namespaces = f.Namespaces });
			expressionFilters.Init(new ExpressionArguments(
				response.MessageContentFilterDialect, contentFilters.ToArray(),
				response.TopicExpressionDialect, topicFilters.ToArray(),
				response.TopicSet, namespaces), false);
			filterState.Visibility = Visibility.Collapsed;
			expressionFilters.Visibility = Visibility.Visible;
			footer.Visibility = Visibility.Visible;
		}

		void ShowFilterCount() {
			page.SetSettings(filterSettings, evarg.filters.Count == 0 ? "Filters" : "Filters (" + evarg.filters.Count + ")");
		}

		void Subscribe() {
			container.Resolve<EventAggregator>().GetEvent<AddEventsFilterClick>().Publish(evarg);
		}

		void ExploreNamespaces(IEnumerable<XmlElement> elements) {
			foreach (var e in elements) {
				var ns = e.NamespaceURI;
				if (!String.IsNullOrEmpty(ns)) {
					var prefix = String.IsNullOrEmpty(e.Prefix) ? e.GetPrefixOfNamespace(ns) : e.Prefix;
					if (String.IsNullOrEmpty(prefix)) {
						prefix = "ns";
					}
					var free = prefix;
					string known;
					for (var i = 0; namespaces.TryGetValue(free, out known) && known != ns; ++i) {
						free = prefix + i;
					}
					namespaces[free] = ns;
				}
				ExploreNamespaces(e.ChildNodes.OfType<XmlElement>());
			}
		}

		public void Dispose() {
			disposables.Dispose();
		}
	}
}
