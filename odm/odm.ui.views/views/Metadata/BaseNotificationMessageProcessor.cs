using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml;
using onvif.services;
using utils;

namespace odm.ui.views
{
    public abstract class BaseNotificationMessageProcessor<TSnapshot> : INotificationMessageProcessor where TSnapshot: VAEntitySnapshot
    {
        readonly string videoSourceToken;
        readonly string videoSourceConfToken;
        readonly string videoAnalyticsConfToken;

        readonly Action<TSnapshot> changed;
        readonly Action<TSnapshot> initialized;
        readonly Action<TSnapshot> deleted;

        public BaseNotificationMessageProcessor(string videoSourceToken, string videoSourceConfToken, string videoAnalyticsConfToken, Action<TSnapshot> initialized, Action<TSnapshot> changed, Action<TSnapshot> deleted)
        {
            this.videoSourceToken = videoSourceToken;
            this.videoSourceConfToken = videoSourceConfToken;
            this.videoAnalyticsConfToken = videoAnalyticsConfToken;


            this.initialized = initialized;
            this.changed = changed;
            this.deleted = deleted;
        }

        protected abstract bool VerifyTopic(TopicExpressionType topic);

        public void Process(NotificationMessageHolderType nm)
        {
            var topic = nm.Topic;
            if (topic != null)
            {
                if (VerifyTopic(topic))
                    Parse(topic, nm.Message);
            }
        }

        /// <summary>Returns null if there is nothing to show.</summary>
        protected abstract TSnapshot Parse(TopicExpressionType topic, Message message);

        static readonly string[] stateNames = { "State", "IsMotion", "IsInside", "HasCrossed", "Active" };

        /// <summary>Whether the event is active, or null if it doesn't say.</summary>
        protected static bool? GetState(Message message)
        {
            var value = GetValue(message.data, stateNames);
            if (value == null)
                return null;
            value = value.Trim().ToLowerInvariant();
            if (value == "true" || value == "1")
                return true;
            if (value == "false" || value == "0")
                return false;
            return null;
        }

        /// <summary>The name of the rule that raised the event, or an empty string.</summary>
        protected static string GetRule(Message message)
        {
            return GetValue(message.source, "Rule", "RuleName") ?? "";
        }

        /// <summary>The object that the event is about, or an empty string. Older cameras send it as the key.</summary>
        protected static string GetObjectId(Message message)
        {
            return GetValue(message.key, "ObjectId") ?? GetValue(message.data, "ObjectId") ?? "";
        }

        static string GetValue(ItemList items, params string[] names)
        {
            if (items == null || items.simpleItem == null)
                return null;
            return items.simpleItem
                .Where(item => names.Contains(item.name, StringComparer.OrdinalIgnoreCase))
                .Select(item => item.value)
                .FirstOrDefault();
        }

        private void Parse(TopicExpressionType topic, XmlElement msg)
        {
            var message = msg.Deserialize<Message>();

            //an event without an operation is a single occurrence, not the initial state of something
            var propertyOperation = message.propertyOperationSpecified ? message.propertyOperation : PropertyOperation.changed;

            if (message.source != null && message.source.simpleItem != null)
            {
                foreach (var simpleItem in message.source.simpleItem)
                {
                    if (simpleItem.name == "VideoSourceToken" && videoSourceToken != null && simpleItem.value != videoSourceToken)
                        return;
                    if (simpleItem.name == "VideoSourceConfigurationToken" && videoSourceConfToken != null && simpleItem.value != videoSourceConfToken)
                        return;
                    if (simpleItem.name == "VideoAnalyticsConfigurationToken" && videoAnalyticsConfToken != null && simpleItem.value != videoAnalyticsConfToken)
                        return;
                }
            }

            if (message.data == null)
                return;

            var snapshot = Parse(topic, message);
            if (snapshot == null)
                return;
            snapshot.Time = message.utcTime;


            if (this.initialized != null && propertyOperation == PropertyOperation.initialized)
                this.initialized(snapshot);
            if (this.changed != null && propertyOperation == PropertyOperation.changed)
                this.changed(snapshot);
            if (this.deleted != null && propertyOperation == PropertyOperation.deleted)
                this.deleted(snapshot);
            
        } 
    }
}
