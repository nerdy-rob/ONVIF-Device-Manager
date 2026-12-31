using System;
using System.Linq;
using onvif.services;

namespace odm.ui.views {

	/// <summary>
	/// Compares event topics without their namespace prefixes, because each camera chooses its own:
	/// "tns1:VideoAnalytics/tnsx:MotionAlarm" is "VideoAnalytics/MotionAlarm" here.
	/// </summary>
	public static class EventTopic {
		//Names from the ONVIF Analytics and Imaging service specifications, and the ones ODM has always known
		public static readonly string[] Motion = {
			"VideoAnalytics/MotionAlarm", "VideoSource/MotionAlarm",
			"RuleEngine/CellMotionDetector/Motion", "RuleEngine/MotionRegionDetector/Motion"
		};
		public static readonly string[] ObjectMotion = { "VideoAnalytics/ObjectMotion" };
		public static readonly string[] ObjectInside = { "RuleEngine/FieldDetector/ObjectIsInside", "RuleEngine/FieldDetector/ObjectsInside" };
		public static readonly string[] Loitering = { "RuleEngine/FieldDetector/LoiteringAlarm", "RuleEngine/LoiteringDetector/ObjectIsLoitering" };
		public static readonly string[] Abandoned = { "RuleEngine/FieldDetector/AbandonedAlarm", "RuleEngine/ObjectAbandoned" };
		public static readonly string[] LineCrossed = { "RuleEngine/LineDetector/Object", "RuleEngine/LineDetector/Crossed" };

		static readonly string[] handled = new[] { Motion, ObjectMotion, ObjectInside, Loitering, Abandoned, LineCrossed }.SelectMany(t => t).ToArray();
		static readonly string[] analyticsRoots = { "RuleEngine/", "VideoAnalytics/", "CameraApplicationPlatform/" };

		public static string Normalize(string topic) {
			var parts = (topic ?? "").Trim().Split('/').Select(part => part.Substring(part.LastIndexOf(':') + 1).Trim());
			return string.Join("/", parts.ToArray());
		}

		/// <summary>The topic without prefixes, or an empty string.</summary>
		public static string Normalize(TopicExpressionType topic) {
			if (topic == null || topic.Any == null) {
				return "";
			}
			return Normalize(string.Concat(topic.Any.Where(node => node != null).Select(node => node.InnerText).ToArray()));
		}

		public static bool IsOneOf(TopicExpressionType topic, string[] names) {
			return names.Contains(Normalize(topic));
		}

		/// <summary>True for a topic about video analytics that none of the specific processors handles.</summary>
		public static bool IsOtherAnalytics(TopicExpressionType topic) {
			var name = Normalize(topic);
			return analyticsRoots.Any(root => name.StartsWith(root, StringComparison.Ordinal)) && !handled.Contains(name);
		}
	}
}
