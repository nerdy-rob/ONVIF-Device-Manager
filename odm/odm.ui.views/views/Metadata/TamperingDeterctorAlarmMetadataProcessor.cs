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
    public enum TamperingDetectorAlarms
    {
        SignalLoss,
        ImageTooNoisy, 
        ImageTooDark,
        ImageTooBright,
        ImageTooBlurry,
        CameraRedirected,
        CameraObstructed,
        GlobalSceneChange
    }

    public class TamperingDetectorAlarmSnapshot : VAEntitySnapshot
    {
        public TamperingDetectorAlarms Type { get; set; }
        public bool State { get; set; }
    
        public override VAEntity Create()
        {
            return new TamperingDetectorAlarm(this.Type);
        }
    }

    public class TamperingDetectorAlarm : VAAlarm
    {
        public TamperingDetectorAlarms Type { get; private set; }

        public TamperingDetectorAlarm(TamperingDetectorAlarms type)
        {
            this.Type = type;
        }

        public override string ToString()
        {
            return string.Format("{0}", this.Type);
        }

        public override bool Fit(VAEntitySnapshot snapshot)
        {
            return snapshot is TamperingDetectorAlarmSnapshot
                && ((TamperingDetectorAlarmSnapshot)snapshot).Type == this.Type;
        }

        public override void Update(VAEntitySnapshot snapshot1, Func<double,double> scaleX, Func<double,double> scaleY)
        {
            if (!Fit(snapshot1))
                throw new InvalidOperationException();

            TamperingDetectorAlarmSnapshot snapshot = (TamperingDetectorAlarmSnapshot)snapshot1;

            this.State = snapshot.State;
            FireUpdated();
        }
    }

    public class TamperingDetectorAlarmMetadataProcessor : BaseNotificationMessageProcessor<TamperingDetectorAlarmSnapshot>
    {
        public TamperingDetectorAlarmMetadataProcessor(string videoSourceToken, string videoAnalyticsConfToken, Action<TamperingDetectorAlarmSnapshot> initialized, Action<TamperingDetectorAlarmSnapshot> changed, Action<TamperingDetectorAlarmSnapshot> deleted)
            : base(videoSourceToken, null, videoAnalyticsConfToken, initialized, changed, deleted)
        {
        }

        readonly static Dictionary<string, TamperingDetectorAlarms> topics = new Dictionary<string, TamperingDetectorAlarms>();
        static TamperingDetectorAlarmMetadataProcessor()
        {
            topics.Add("VideoSource/SignalLoss", TamperingDetectorAlarms.SignalLoss);
            topics.Add("VideoSource/SignalTooNoisy", TamperingDetectorAlarms.ImageTooNoisy);
            topics.Add("VideoSource/ImageTooDark", TamperingDetectorAlarms.ImageTooDark);
            topics.Add("VideoSource/ImageTooBright", TamperingDetectorAlarms.ImageTooBright);
            topics.Add("VideoSource/ImageTooBlurry", TamperingDetectorAlarms.ImageTooBlurry);
            topics.Add("VideoSource/CameraRedirected", TamperingDetectorAlarms.CameraRedirected);
            topics.Add("VideoSource/CameraObstructed", TamperingDetectorAlarms.CameraObstructed);
            //the standard names, which end with the service that raised the alarm
            foreach (var service in new[] { "/ImagingService", "/AnalyticsService", "/RecordingService" })
            {
                topics.Add("VideoSource/ImageTooDark" + service, TamperingDetectorAlarms.ImageTooDark);
                topics.Add("VideoSource/ImageTooBright" + service, TamperingDetectorAlarms.ImageTooBright);
                topics.Add("VideoSource/ImageTooBlurry" + service, TamperingDetectorAlarms.ImageTooBlurry);
                topics.Add("VideoSource/GlobalSceneChange" + service, TamperingDetectorAlarms.GlobalSceneChange);
            }
        }

        protected override bool VerifyTopic(TopicExpressionType topic)
        {
            return topics.ContainsKey(EventTopic.Normalize(topic));
        }

        protected override TamperingDetectorAlarmSnapshot Parse(TopicExpressionType topic, Message message)
        {
            return new TamperingDetectorAlarmSnapshot
                {
                    Type = topics[EventTopic.Normalize(topic)],
                    State = GetState(message) ?? false
                };
        }
    }
}
