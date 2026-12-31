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

    public class AbandonedItemAlarmSnapshot : VAEntitySnapshot
    {
        public bool State { get; set; }
        public string Rule { get; set; }
        public string ObjectId { get; set; }

        public override VAEntity Create()
        {
            return new AbandonedItemAlarm(this.Rule, this.ObjectId);
        }
    }

    public class AbandonedItemAlarm : VAAlarm
    {
        public string Rule {get; private set;}
        public string ObjectId { get; private set; }

        public AbandonedItemAlarm(string rule, string objectId)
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
            return snapshot is AbandonedItemAlarmSnapshot 
                && ((AbandonedItemAlarmSnapshot)snapshot).Rule == this.Rule
                && ((AbandonedItemAlarmSnapshot)snapshot).ObjectId == this.ObjectId;
        }

        public override void Update(VAEntitySnapshot snapshot1, Func<double,double> scaleX, Func<double,double> scaleY)
        {
            if (!Fit(snapshot1))
                throw new InvalidOperationException();
 	        
            AbandonedItemAlarmSnapshot snapshot = (AbandonedItemAlarmSnapshot)snapshot1;

            this.State = snapshot.State;
            FireUpdated();
        }
    }

    public class AbandonedItemAlarmMetadataProcessor : BaseNotificationMessageProcessor<AbandonedItemAlarmSnapshot>
    {
        public AbandonedItemAlarmMetadataProcessor(string videoSourceConfToken, string videoAnalyticsConfToken, Action<AbandonedItemAlarmSnapshot> initialized, Action<AbandonedItemAlarmSnapshot> changed, Action<AbandonedItemAlarmSnapshot> deleted)
            : base(null, videoSourceConfToken, videoAnalyticsConfToken, initialized, changed, deleted)
        {
        }

        protected override bool VerifyTopic(TopicExpressionType topic)
        {
            return EventTopic.IsOneOf(topic, EventTopic.Abandoned);
        }

        protected override AbandonedItemAlarmSnapshot Parse(TopicExpressionType topic, Message message)
        {
            //the standard event has no state: it is only sent when there is something to report
            return new AbandonedItemAlarmSnapshot
                {
                    State = GetState(message) ?? true,
                    Rule = GetRule(message),
                    ObjectId = GetObjectId(message)
                };
        }
    }
}
