using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;

using odm.models;
using odm.core;
using utils;
using odm.infra;
using System.Xml.Serialization;
using System.IO;
using Prism.Commands;

namespace odm.ui.core {
    public class DeviceDescriptionHolder:DependencyObject {
        public DeviceDescriptionHolder() {
			deleteDevice = new DelegateCommand(() => {
				if (OnDelete != null)
					OnDelete(this);
			});
			editDeviceUri = new DelegateCommand(() => {
				if (OnEdit != null) {
					OnEdit(this);
				}
			});
			editDeviceLogin = new DelegateCommand(() => {
				if (OnLogin != null)
					OnLogin(this);
			});
			togglePin = new DelegateCommand(() => {
				IsPinned = !IsPinned;
				if (OnPin != null)
					OnPin(this);
			});
        }

		public bool IsInvalidUris = false;

#region ManualAdd
 		public void FillCommands(Action<DeviceDescriptionHolder> OnDelete, Action<DeviceDescriptionHolder> OnEdit) {
			this.OnDelete = OnDelete;
			this.OnEdit = OnEdit;
		}
		Action<DeviceDescriptionHolder> OnDelete; 
		Action<DeviceDescriptionHolder> OnEdit;

		/// <summary>Called to set a separate login for a device found by discovery.</summary>
		public Action<DeviceDescriptionHolder> OnLogin;

		/// <summary>Called when the user pins the device to the top of the list, or unpins it.</summary>
		public Action<DeviceDescriptionHolder> OnPin;
		public DelegateCommand togglePin { get; private set; }
		public bool IsPinned {
			get { return (bool)GetValue(IsPinnedProperty); }
			set { SetValue(IsPinnedProperty, value); }
		}
		public static readonly DependencyProperty IsPinnedProperty = DependencyProperty.Register("IsPinned", typeof(bool), typeof(DeviceDescriptionHolder));

		public bool IsManual { get; set; }
		public ManualDevice ManualDevice { get; set; }

		public DelegateCommand deleteDevice {
			get { return (DelegateCommand)GetValue(deleteDeviceProperty); }
			set { SetValue(deleteDeviceProperty, value); }
		}
		public static readonly DependencyProperty deleteDeviceProperty = DependencyProperty.Register("deleteDevice", typeof(DelegateCommand), typeof(DeviceDescriptionHolder));

		public DelegateCommand editDeviceUri {
			get { return (DelegateCommand)GetValue(editDeviceUriProperty); }
			set { SetValue(editDeviceUriProperty, value); }
		}
		public static readonly DependencyProperty editDeviceUriProperty = DependencyProperty.Register("editDeviceUri", typeof(DelegateCommand), typeof(DeviceDescriptionHolder));

		public DelegateCommand editDeviceLogin {
			get { return (DelegateCommand)GetValue(editDeviceLoginProperty); }
			set { SetValue(editDeviceLoginProperty, value); }
		}
		public static readonly DependencyProperty editDeviceLoginProperty = DependencyProperty.Register("editDeviceLogin", typeof(DelegateCommand), typeof(DeviceDescriptionHolder));
#endregion

        public void Init(IChangeTrackable<IIdentificationModel> model) {
            this.CreateBinding(NameProperty, model.current, x => x.name);
            this.CreateBinding(LocationProperty, model.current, x => x.location);
            this.CreateBinding(DeviceIconUriProperty, model.current, x => x.iconUri); 
            this.CreateBinding(FirmwareProperty, model.current, x => x.firmware);
			//this.CreateBinding(AddressProperty, model.current, x => x.ip);//return session.deviceUri.Host;
			if (session != null && session.deviceUri != null)
				Address = session.deviceUri.Host;
			else {
				Address = model.current.ip;
			}
            this.CreateBinding(ManufacturerProperty, model.current, x => x.manufacturer);
            this.CreateBinding(DeviceModelProperty, model.current, x => x.model);
        }

        /// <summary>The login that opened this device, or the first one to try. Null means anonymous.</summary>
        public System.Net.NetworkCredential Account { get; set; }

        /// <summary>Whether the device answered at the last refresh, and to which login.</summary>
        public void SetState(DeviceState state, Exception error = null) {
            State = state;
            StatusDetail = error == null ? null : DeviceStates.Detail(error);
            StatusText = DeviceStates.Describe(state, !DeviceLogins.Find(Uris).IsAnonymous, Account == null);
        }
        public DeviceState State {
            get { return (DeviceState)GetValue(StateProperty); }
            private set { SetValue(StateProperty, value); }
        }
        public static readonly DependencyProperty StateProperty =
            DependencyProperty.Register("State", typeof(DeviceState), typeof(DeviceDescriptionHolder));
        public string StatusText {
            get { return (string)GetValue(StatusTextProperty); }
            private set { SetValue(StatusTextProperty, value); }
        }
        public static readonly DependencyProperty StatusTextProperty =
            DependencyProperty.Register("StatusText", typeof(string), typeof(DeviceDescriptionHolder));

        /// <summary>What went wrong, in the words of the device or of Windows. Null if nothing did.</summary>
        public string StatusDetail {
            get { return (string)GetValue(StatusDetailProperty); }
            private set { SetValue(StatusDetailProperty, value); }
        }
        public static readonly DependencyProperty StatusDetailProperty =
            DependencyProperty.Register("StatusDetail", typeof(string), typeof(DeviceDescriptionHolder));

        public Uri[] Uris { get; set; }
        public string Address {
            get { return (string)GetValue(AddressProperty); }
            set { SetValue(AddressProperty, value); }
        }
        // Using a DependencyProperty as the backing store for Address.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty AddressProperty =
            DependencyProperty.Register("Address", typeof(string), typeof(DeviceDescriptionHolder));

        public string DeviceModel {
            get { return (string)GetValue(DeviceModelProperty); }
            set { SetValue(DeviceModelProperty, value); }
        }
        public static readonly DependencyProperty DeviceModelProperty =
            DependencyProperty.Register("DeviceModel", typeof(string), typeof(DeviceDescriptionHolder));

        public string Manufacturer {
            get { return (string)GetValue(ManufacturerProperty); }
            set { SetValue(ManufacturerProperty, value); }
        }
        public static readonly DependencyProperty ManufacturerProperty =
            DependencyProperty.Register("Manufacturer", typeof(string), typeof(DeviceDescriptionHolder));

        public string Firmware {
            get { return (string)GetValue(FirmwareProperty); }
            set { SetValue(FirmwareProperty, value); }
        }
        // Using a DependencyProperty as the backing store for Firmware.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty FirmwareProperty =
            DependencyProperty.Register("Firmware", typeof(string), typeof(DeviceDescriptionHolder));

        public string Location {
            get { return (string)GetValue(LocationProperty); }
            set { SetValue(LocationProperty, value); }
        }
        // Using a DependencyProperty as the backing store for Location.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty LocationProperty =
            DependencyProperty.Register("Location", typeof(string), typeof(DeviceDescriptionHolder));

        public string Name {
            get { return ( string)GetValue(NameProperty); }
            set { SetValue(NameProperty, value); }
        }
        // Using a DependencyProperty as the backing store for Name.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty NameProperty =
            DependencyProperty.Register("Name", typeof( string), typeof(DeviceDescriptionHolder));

		//TODO:place it in synesis specific plugin
		public string DeviceIconUri {
			get { return (string)GetValue(DeviceIconUriProperty); }
			set { SetValue(DeviceIconUriProperty, value); }
		}
		public static readonly DependencyProperty DeviceIconUriProperty =
			DependencyProperty.Register("DeviceIconUri", typeof(string), typeof(DeviceDescriptionHolder));

        public IIdentificationModel model {
            get { return (IIdentificationModel)GetValue(modelProperty); }
            set { SetValue(modelProperty, value);}
        }
        // Using a DependencyProperty as the backing store for model.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty modelProperty =
            DependencyProperty.Register("model", typeof(IIdentificationModel), typeof(DeviceDescriptionHolder));

        public INvtSession session {
            get { return (INvtSession)GetValue(sessionProperty); }
            set { SetValue(sessionProperty, value); }
        }
        // Using a DependencyProperty as the backing store for session.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty sessionProperty =
            DependencyProperty.Register("session", typeof(INvtSession), typeof(DeviceDescriptionHolder));
    }

	[XmlRootAttribute(ElementName = "ManualDevice", IsNullable = false)]
	public class ManualDevice {
		public string DevUri { get; set; }
	}
	public class ManualUriManager {
		static string path = AppDefaults.ConfigFolderPath + "manuallist.xml";
		public static void Save(List<ManualDevice> manlist) {
			try {
				if (File.Exists(path))
					File.Delete(path);

				using (var sr = File.CreateText(path)) {
					XmlSerializer serializer = new XmlSerializer(typeof(List<ManualDevice>));

					serializer.Serialize(sr, manlist);
				}
			} catch (Exception err) {
				dbg.Error(err);
			}
		}
		public static List<ManualDevice> Load() {
			if (!File.Exists(path))
				return new List<ManualDevice>();
			try {
				using (var sr = File.OpenText(path)) {
					XmlSerializer deserializer = new XmlSerializer(typeof(List<ManualDevice>));
					List<ManualDevice> manlst;
					manlst = (List<ManualDevice>)deserializer.Deserialize(sr);
					return manlst;
				}
			} catch (Exception err) {
				dbg.Error(err);
				return new List<ManualDevice>();
			}
		}
	}
}
