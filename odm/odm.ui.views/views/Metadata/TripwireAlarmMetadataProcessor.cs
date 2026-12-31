using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Xml;
using System.Xml.Serialization;
using odm.player;
using onvif.services;
using utils;

namespace odm.ui.views
{

    public class TripwireAlarmSnapshot : VAEntitySnapshot
    {
        public bool HasCrossed { get; set; }
        public string Rule { get; set; }
        public string ObjectId { get; set; }

        public override VAEntity Create()
        {
            return new TripwireAlarm(this.Rule, this.ObjectId);
        }
    }

    public class TripwireAlarm : VAAlarm
    {
        public string Rule {get; private set;}
        public string ObjectId { get; private set; }
        public bool HasCrossed { get; set; }

        public override bool State 
        { 
            get { return this.HasCrossed; }
            set { this.HasCrossed = value; }
        }

        public TripwireAlarm(string rule, string objectId)
        {
            this.Rule = rule;
            this.ObjectId = objectId;
        }

        public override string ToString()
        {
            return Describe(Name, Rule, ObjectId);
        }
        

        public override bool Fit(VAEntitySnapshot snapshot)
        {
            return snapshot is TripwireAlarmSnapshot 
                && ((TripwireAlarmSnapshot)snapshot).Rule == this.Rule
                && ((TripwireAlarmSnapshot)snapshot).ObjectId == this.ObjectId;
        }

        public override void Update(VAEntitySnapshot snapshot1, Func<double,double> scaleX, Func<double,double> scaleY)
        {
            if (!Fit(snapshot1))
                throw new InvalidOperationException();
 	        
            TripwireAlarmSnapshot snapshot = (TripwireAlarmSnapshot)snapshot1;

            this.HasCrossed = snapshot.HasCrossed;
            FireUpdated();
        }
    }

    public class TripwireAlarmMetadataProcessor : BaseNotificationMessageProcessor<TripwireAlarmSnapshot>
    {
        public TripwireAlarmMetadataProcessor(string videoSourceConfToken, string videoAnalyticsConfToken, Action<TripwireAlarmSnapshot> initialized, Action<TripwireAlarmSnapshot> changed, Action<TripwireAlarmSnapshot> deleted)
            : base(null, videoSourceConfToken, videoAnalyticsConfToken, initialized, changed, deleted)
        {
        }

        protected override bool VerifyTopic(TopicExpressionType topic)
        {
            return EventTopic.IsOneOf(topic, EventTopic.LineCrossed);
        }

        protected override TripwireAlarmSnapshot Parse(TopicExpressionType topic, Message message)
        {
            //the standard event has no state: it is only sent when there is something to report
            return new TripwireAlarmSnapshot
                {
                    HasCrossed = GetState(message) ?? true,
                    Rule = GetRule(message),
                    ObjectId = GetObjectId(message)
                };
        }
    }
}
