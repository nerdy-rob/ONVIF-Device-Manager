using System;
using onvif.services;

namespace odm.ui.views {

	public class RuleAlarmSnapshot : VAEntitySnapshot {
		public string Topic { get; set; }
		public string Rule { get; set; }
		public string ObjectId { get; set; }
		public bool State { get; set; }

		public override VAEntity Create() {
			return new RuleAlarm(Topic, Rule, ObjectId);
		}
	}

	/// <summary>An alarm that ODM has no special knowledge of. Shows the last part of its topic, and its rule.</summary>
	public class RuleAlarm : VAAlarm {
		readonly string topic;
		readonly string rule;
		readonly string objectId;

		public RuleAlarm(string topic, string rule, string objectId) {
			this.topic = topic;
			this.rule = rule;
			this.objectId = objectId;
		}

		public override string Name {
			get { return topic.Substring(topic.LastIndexOf('/') + 1); }
		}

		public override string ToString() {
			return Describe(Name, rule, objectId);
		}

		public override bool Fit(VAEntitySnapshot snapshot) {
			var alarm = snapshot as RuleAlarmSnapshot;
			return alarm != null && alarm.Topic == topic && alarm.Rule == rule && alarm.ObjectId == objectId;
		}

		public override void Update(VAEntitySnapshot snapshot, Func<double, double> scaleX, Func<double, double> scaleY) {
			if (!Fit(snapshot))
				throw new InvalidOperationException();
			State = ((RuleAlarmSnapshot)snapshot).State;
			FireUpdated();
		}
	}

	/// <summary>
	/// Shows analytics events that no other processor handles, such as the ones that a manufacturer has added,
	/// provided that they say whether they are active.
	/// </summary>
	public class RuleAlarmMetadataProcessor : BaseNotificationMessageProcessor<RuleAlarmSnapshot> {
		public RuleAlarmMetadataProcessor(string videoSourceConfToken, string videoAnalyticsConfToken, Action<RuleAlarmSnapshot> initialized, Action<RuleAlarmSnapshot> changed, Action<RuleAlarmSnapshot> deleted)
			: base(null, videoSourceConfToken, videoAnalyticsConfToken, initialized, changed, deleted) {
		}

		protected override bool VerifyTopic(TopicExpressionType topic) {
			return EventTopic.IsOtherAnalytics(topic);
		}

		protected override RuleAlarmSnapshot Parse(TopicExpressionType topic, Message message) {
			var state = GetState(message);
			if (state == null)
				return null;
			return new RuleAlarmSnapshot {
				Topic = EventTopic.Normalize(topic),
				Rule = GetRule(message),
				ObjectId = GetObjectId(message),
				State = state.Value
			};
		}
	}
}
