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

    public class RegionMotionAlarmSnapshot : VAEntitySnapshot
    {
        public bool State { get; set; }
        public string Rule { get; set; }
        public string ObjectId { get; set; }

        public override VAEntity Create()
        {
            return new RegionMotionAlarm(this.Rule, this.ObjectId);
        }
    }

    public class RegionMotionAlarm : VAAlarm
    {
        public string Rule {get; private set;}
        public string ObjectId { get; private set; }
        
        public RegionMotionAlarm(string rule, string objectId)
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
 	        return snapshot is RegionMotionAlarmSnapshot 
                && ((RegionMotionAlarmSnapshot)snapshot).Rule == this.Rule
                && ((RegionMotionAlarmSnapshot)snapshot).ObjectId == this.ObjectId;
        }

        public override void Update(VAEntitySnapshot snapshot1, Func<double,double> scaleX, Func<double,double> scaleY)
        {
            if (!Fit(snapshot1))
                throw new InvalidOperationException();
 	        
            RegionMotionAlarmSnapshot snapshot = (RegionMotionAlarmSnapshot)snapshot1;

            this.State = snapshot.State;
            FireUpdated();
        }
    }

    public class RegionMotionAlarmMetadataProcessor : BaseNotificationMessageProcessor<RegionMotionAlarmSnapshot>
    {
        public RegionMotionAlarmMetadataProcessor(string videoSourceConfToken, string videoAnalyticsConfToken, Action<RegionMotionAlarmSnapshot> initialized, Action<RegionMotionAlarmSnapshot> changed, Action<RegionMotionAlarmSnapshot> deleted)
            : base(null, videoSourceConfToken, videoAnalyticsConfToken, initialized, changed, deleted)
        {
        }

        protected override bool VerifyTopic(TopicExpressionType topic)
        {
            return EventTopic.IsOneOf(topic, EventTopic.ObjectInside);
        }

        protected override RegionMotionAlarmSnapshot Parse(TopicExpressionType topic, Message message)
        {
            return new RegionMotionAlarmSnapshot
                {
                    State = GetState(message) ?? false,
                    Rule = GetRule(message),
                    ObjectId = GetObjectId(message)
                };
        }
    }
}
