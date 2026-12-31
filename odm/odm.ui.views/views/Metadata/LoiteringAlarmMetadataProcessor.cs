using System;
using System.Collections.Generic;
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

    public class LoiteringAlarmSnapshot : VAEntitySnapshot
    {
        public string Rule { get; set; }
        public string ObjectId { get; set; }
        public bool State { get; set; }
    
        public override VAEntity Create()
        {
 	        return new LoiteringAlarm(this.Rule, this.ObjectId);
        }
    }

    public class LoiteringAlarm : VAAlarm
    {

        public string Rule {get; private set;}
        public string ObjectId { get; private set; }
        
        public LoiteringAlarm(string rule, string objectId)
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
 	        return snapshot is LoiteringAlarmSnapshot 
                && ((LoiteringAlarmSnapshot)snapshot).Rule == this.Rule
                && ((LoiteringAlarmSnapshot)snapshot).ObjectId == this.ObjectId;
        }

        public override void Update(VAEntitySnapshot snapshot1, Func<double,double> scaleX, Func<double,double> scaleY)
        {
            if (!Fit(snapshot1))
                throw new InvalidOperationException();

            LoiteringAlarmSnapshot snapshot = (LoiteringAlarmSnapshot)snapshot1;

            this.State = snapshot.State;
            FireUpdated();
        }
    }

    public class LoiteringAlarmMetadataProcessor : BaseNotificationMessageProcessor<LoiteringAlarmSnapshot>
    {
        public LoiteringAlarmMetadataProcessor(string videoSourceConfToken, string videoAnalyticsConfToken, Action<LoiteringAlarmSnapshot> initialized, Action<LoiteringAlarmSnapshot> changed, Action<LoiteringAlarmSnapshot> deleted)
            : base(null, videoSourceConfToken, videoAnalyticsConfToken, initialized, changed, deleted)
        {
        }

        protected override bool VerifyTopic(TopicExpressionType topic)
        {
            return EventTopic.IsOneOf(topic, EventTopic.Loitering);
        }

        protected override LoiteringAlarmSnapshot Parse(TopicExpressionType topic, Message message)
        {
            //the standard event has no state: it is only sent when there is something to report
            return new LoiteringAlarmSnapshot
                {
                    State = GetState(message) ?? true,
                    Rule = GetRule(message),
                    ObjectId = GetObjectId(message)
                };
        }
    }
}
