using System;
using System.Linq;
using System.Xml;
using System.Xml.Schema;
using onvif.services;

namespace odm.ui.core {

	/// <summary>
	/// Fills in what a device leaves out when it describes its rules and modules. Many devices use the types of
	/// ONVIF itself without sending a schema for them, or have a rule of a type that they don't list.
	/// </summary>
	public static class RuleTypes {
		const string tt = "http://www.onvif.org/ver10/schema";

		/// <summary>What the device says about the type of a rule or module, or else what can be seen from its settings.</summary>
		public static ConfigDescription Describe(Config config, ConfigDescription[] types) {
			var known = (types ?? new ConfigDescription[0]).Where(t => t != null && t.name != null).ToArray();
			var found = known.FirstOrDefault(t => t.name == config.type)
				//some devices mix up the namespaces
				?? known.FirstOrDefault(t => config.type != null && t.name.Name == config.type.Name);
			if (found != null) {
				return found;
			}
			var settings = config.parameters == null ? null : config.parameters.simpleItem;
			return new ConfigDescription {
				name = config.type ?? new XmlQualifiedName(""),
				parameters = new ItemListDescription {
					simpleItemDescription = (settings ?? new ItemList.SimpleItem[0]).Select(s =>
						new ItemListDescription.SimpleItemDescription { name = s.name, type = new XmlQualifiedName("string", XmlSchema.Namespace) }).ToArray()
				}
			};
		}

		/// <summary>A shape to start from, in the middle of the picture, or null if the type isn't one of ONVIF's shapes.</summary>
		public static XmlElement DefaultShape(XmlQualifiedName type) {
			if (type == null || type.Namespace != tt) {
				return null;
			}
			const string line = "<tt:Point x=\"-0.5\" y=\"0\"/><tt:Point x=\"0.5\" y=\"0\"/>";
			const string area = "<tt:Point x=\"-0.5\" y=\"-0.5\"/><tt:Point x=\"-0.5\" y=\"0.5\"/><tt:Point x=\"0.5\" y=\"0.5\"/><tt:Point x=\"0.5\" y=\"-0.5\"/>";
			string content;
			switch (type.Name) {
				case "Polyline": content = line; break;
				case "PolylineArray": content = "<tt:Segment>" + line + "</tt:Segment>"; break;
				case "PolylineArrayConfiguration": content = "<tt:PolylineArray><tt:Segment>" + line + "</tt:Segment></tt:PolylineArray>"; break;
				case "Polygon": content = area; break;
				case "PolygonConfiguration": content = "<tt:Polygon>" + area + "</tt:Polygon>"; break;
				default: return null;
			}
			var xml = new XmlDocument { XmlResolver = null };
			xml.LoadXml("<tt:" + type.Name + " xmlns:tt=\"" + tt + "\">" + content + "</tt:" + type.Name + ">");
			return xml.DocumentElement;
		}

		public static Exception MissingShape(string name, XmlQualifiedName type) {
			return new InvalidOperationException("This type needs the setting \"" + name + "\" (" + (type == null ? "no type" : type.Name) +
				"), and the device doesn't say what that looks like, so it can't be created here. Create it on the device's web page, and then use Modify.");
		}
	}
}
