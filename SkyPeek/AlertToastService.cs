/*
- SkyPeek
- Copyright (C) 2026 Kevin Stanislawski
 *
- This program is free software: you can redistribute it and/or modify
- it under the terms of the GNU General Public License as published by
- the Free Software Foundation, either version 3 of the License, or
- (at your option) any later version.
 *
- This program is distributed in the hope that it will be useful,
- but WITHOUT ANY WARRANTY; without even the implied warranty of
- MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
- GNU General Public License for more details.
 *
- You should have received a copy of the GNU General Public License
- along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security;
using System.Windows;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace SkyPeek
{
	[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.19041.0")]
	internal static class AlertToastService
	{
		internal enum ToastActivationAction
		{
			None,
			ViewAlerts,
			OpenUpdate,
			DismissUpdateToast
		}

		internal const string AppUserModelId = "crustyoldhuman.SkyPeek";
		internal const string ActivatorClsid = "A6E4D91B-7C3F-4E2A-9B81-5D2F1C8A4E63";
		internal const string ToastActivatedArg = "-ToastActivated";

		private const string AlertToastTag = "SkyPeekAlert";
		private const string AlertToastGroup = "Alerts";
		private const string UpdateToastTag = "SkyPeekUpdate";
		private const string UpdateToastGroup = "Updates";
		private const uint ClsCtxLocalServer = 0x4;
		private const uint RegClsMultipleUse = 0x1;

		private static readonly Lock _syncLock = new();
		private static readonly Lazy<bool> _isPackaged = new(DetectPackagedIdentity);
		private static readonly StrategyBasedComWrappers _comWrappers = new();

		internal static bool IsPackaged => _isPackaged.Value;

		private static ToastNotification? _activeToast;
		private static ToastNotification? _activeUpdateToast;
		private static Action<ToastActivationAction, string?>? _activationHandler;
		private static string? _pendingActivationArgs;
		private static bool _hasPendingActivation;
		private static DateTime _lastActivationUtc = DateTime.MinValue;
		private static string? _lastActivationArgs;

		private static NotificationActivationCallback? _comCallback;
		private static NotificationActivatorClassFactory? _comClassFactory;
		private static uint _comRegistrationCookie;
		private static bool _activatorRegistered;

		private static bool DetectPackagedIdentity()
		{
			try
			{
				uint length = 0;
				uint result = NativeMethods.GetCurrentPackageId(ref length, IntPtr.Zero);
				return result == 122; // ERROR_INSUFFICIENT_BUFFER indicates packaged MSIX identity
			}
			catch
			{
				return false;
			}
		}

		internal static void InitializeProcessIdentity()
		{
			if (_isPackaged.Value) return;

			try
			{
				_ = NativeMethods.SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "AlertToastService.InitializeProcessIdentity Failure");
			}
		}

		internal static void RegisterActivator()
		{
			if (_activatorRegistered) return;

			try
			{
				if (!_isPackaged.Value)
				{
					string? iconPath = EnsureToastIconFile();
					EnsureUnpackagedRegistryRegistration(iconPath);
				}

				_comCallback = new NotificationActivationCallback();
				_comClassFactory = new NotificationActivatorClassFactory(_comCallback, _comWrappers);

				IntPtr factoryUnknown = _comWrappers.GetOrCreateComInterfaceForObject(_comClassFactory, CreateComInterfaceFlags.None);
				int hr;
				try
				{
					Guid clsid = new(ActivatorClsid);
					hr = NativeMethods.CoRegisterClassObject(
						in clsid,
						factoryUnknown,
						ClsCtxLocalServer,
						RegClsMultipleUse,
						out _comRegistrationCookie);
				}
				finally
				{
					Marshal.Release(factoryUnknown);
				}

				if (hr == 0)
				{
					_activatorRegistered = true;
				}
				else
				{
					App.LogDiagnostic("AlertToastService", $"CoRegisterClassObject failed with HRESULT 0x{hr:X8}.");
				}
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "AlertToastService.RegisterActivator Failure");
			}
		}

		internal static void Shutdown()
		{
			if (!_activatorRegistered) return;

			try
			{
				if (_comRegistrationCookie != 0)
				{
					_ = NativeMethods.CoRevokeClassObject(_comRegistrationCookie);
					_comRegistrationCookie = 0;
				}
			}
			catch { }
			finally
			{
				_activatorRegistered = false;
				_comClassFactory = null;
				_comCallback = null;
			}
		}

		internal static void SetActivationHandler(Action<ToastActivationAction, string?> handler)
		{
			string? pendingArgs = null;
			bool invokePending = false;

			lock (_syncLock)
			{
				_activationHandler = handler;
				if (_hasPendingActivation)
				{
					pendingArgs = _pendingActivationArgs;
					_pendingActivationArgs = null;
					_hasPendingActivation = false;
					invokePending = true;
				}
			}

			if (invokePending)
			{
				var (action, target) = ParseActivationArgs(pendingArgs);
				if (action != ToastActivationAction.None && action != ToastActivationAction.DismissUpdateToast)
				{
					handler(action, target);
				}
			}
		}

		internal static void ShowAlertToast(string title, string message, string? singleLocation, DateTimeOffset? expirationTimeUtc)
		{
			try
			{
				string? iconPath = EnsureToastIconFile();

				if (!_isPackaged.Value)
				{
					EnsureUnpackagedRegistryRegistration(iconPath);
				}

				if (!_activatorRegistered)
				{
					Application.Current?.Dispatcher.Invoke(RegisterActivator);
				}

				string launchArgs = string.IsNullOrWhiteSpace(singleLocation)
					? "action=viewAlerts"
					: $"action=viewAlerts&location={Uri.EscapeDataString(singleLocation)}";

				string escapedLaunch = SecurityElement.Escape(launchArgs) ?? "action=viewAlerts";
				string escapedTitle = SecurityElement.Escape(title) ?? "New Active Alert!";
				string escapedMessage = SecurityElement.Escape(message) ?? string.Empty;

				string imageXml = string.Empty;
				if (!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath))
				{
					string iconUri = new Uri(iconPath, UriKind.Absolute).AbsoluteUri;
					string escapedIconUri = SecurityElement.Escape(iconUri) ?? string.Empty;
					if (!string.IsNullOrEmpty(escapedIconUri))
					{
						imageXml = $"<image placement=\"appLogoOverride\" src=\"{escapedIconUri}\" />";
					}
				}

				string toastXmlString =
					$"<toast launch=\"{escapedLaunch}\" activationType=\"foreground\">" +
					"<visual>" +
					"<binding template=\"ToastGeneric\">" +
					$"<text>{escapedTitle}</text>" +
					$"<text>{escapedMessage}</text>" +
					imageXml +
					"</binding>" +
					"</visual>" +
					"<actions>" +
					$"<action content=\"View Alert\" arguments=\"{escapedLaunch}\" activationType=\"foreground\" />" +
					"<action content=\"Okay\" arguments=\"dismiss\" activationType=\"system\" />" +
					"</actions>" +
					"<audio silent=\"true\" />" +
					"</toast>";

				var xmlDoc = new XmlDocument();
				xmlDoc.LoadXml(toastXmlString);

				var toast = new ToastNotification(xmlDoc)
				{
					Tag = AlertToastTag,
					Group = AlertToastGroup
				};

				if (expirationTimeUtc.HasValue && expirationTimeUtc.Value > DateTimeOffset.UtcNow)
				{
					toast.ExpirationTime = expirationTimeUtc.Value;
				}

				toast.Activated += (sender, args) =>
				{
					string? activatedArgs = (args as ToastActivatedEventArgs)?.Arguments;
					if (string.IsNullOrWhiteSpace(activatedArgs))
					{
						activatedArgs = launchArgs;
					}
					else if (activatedArgs.Trim().Equals("dismiss", StringComparison.OrdinalIgnoreCase))
					{
						ClearAlertToast();
						return;
					}
					DispatchActivation(activatedArgs);
				};

				toast.Dismissed += (sender, args) =>
				{
					lock (_syncLock)
					{
						if (ReferenceEquals(_activeToast, sender))
						{
							_activeToast = null;
						}
					}
				};

				toast.Failed += (sender, args) =>
				{
					if (args.ErrorCode != null)
					{
						App.LogCrash(args.ErrorCode, "AlertToastService Toast Failed");
					}
					else
					{
						App.LogDiagnostic("AlertToastService", "ToastNotification.Failed fired with null ErrorCode.");
					}
				};

				lock (_syncLock)
				{
					_activeToast = toast;
				}

				ToastNotifier notifier = _isPackaged.Value
					? ToastNotificationManager.CreateToastNotifier()
					: ToastNotificationManager.CreateToastNotifier(AppUserModelId);

				notifier.Show(toast);
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "AlertToastService.ShowAlertToast Failure");
			}
		}

		internal static void ClearAlertToast()
		{
			lock (_syncLock)
			{
				_activeToast = null;
			}

			try
			{
				if (_isPackaged.Value)
				{
					ToastNotificationManager.History.Remove(AlertToastTag, AlertToastGroup);
				}
				else
				{
					ToastNotificationManager.History.Remove(AlertToastTag, AlertToastGroup, AppUserModelId);
				}
			}
			catch (Exception ex)
			{
				App.LogDiagnostic("AlertToastService", $"ClearAlertToast failed: {ex.Message}");
			}
		}

		internal static void ShowUpdateToast(string title, string message, string? version)
		{
			if (_isPackaged.Value) return;

			try
			{
				string? iconPath = EnsureToastIconFile();
				EnsureUnpackagedRegistryRegistration(iconPath);
				if (!_activatorRegistered)
				{
					Application.Current?.Dispatcher.Invoke(RegisterActivator);
				}

				string launchArgs = string.IsNullOrWhiteSpace(version)
					? "action=openUpdate"
					: $"action=openUpdate&version={Uri.EscapeDataString(version)}";

				string escapedLaunch = SecurityElement.Escape(launchArgs) ?? "action=openUpdate";
				string escapedTitle = SecurityElement.Escape(title) ?? "SkyPeek Update Available";
				string escapedMessage = SecurityElement.Escape(message) ?? string.Empty;

				string imageXml = string.Empty;
				if (!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath))
				{
					string iconUri = new Uri(iconPath, UriKind.Absolute).AbsoluteUri;
					string escapedIconUri = SecurityElement.Escape(iconUri) ?? string.Empty;
					if (!string.IsNullOrEmpty(escapedIconUri))
					{
						imageXml = $"<image placement=\"appLogoOverride\" src=\"{escapedIconUri}\" />";
					}
				}

				string toastXmlString =
					$"<toast launch=\"{escapedLaunch}\" activationType=\"foreground\">" +
					"<visual>" +
					"<binding template=\"ToastGeneric\">" +
					$"<text>{escapedTitle}</text>" +
					$"<text>{escapedMessage}</text>" +
					imageXml +
					"</binding>" +
					"</visual>" +
					"<actions>" +
					$"<action content=\"Get Update\" arguments=\"{escapedLaunch}\" activationType=\"foreground\" />" +
					"<action content=\"Update Later\" arguments=\"dismiss\" activationType=\"system\" />" +
					"</actions>" +
					"</toast>";

				var xmlDoc = new XmlDocument();
				xmlDoc.LoadXml(toastXmlString);

				var toast = new ToastNotification(xmlDoc)
				{
					Tag = UpdateToastTag,
					Group = UpdateToastGroup
				};

				toast.Activated += (sender, args) =>
				{
					string? activatedArgs = (args as ToastActivatedEventArgs)?.Arguments;
					if (string.IsNullOrWhiteSpace(activatedArgs))
					{
						activatedArgs = launchArgs;
					}
					DispatchActivation(activatedArgs);
				};

				toast.Dismissed += (sender, args) =>
				{
					lock (_syncLock)
					{
						if (ReferenceEquals(_activeUpdateToast, sender))
						{
							_activeUpdateToast = null;
						}
					}
				};

				toast.Failed += (sender, args) =>
				{
					if (args.ErrorCode != null)
					{
						App.LogCrash(args.ErrorCode, "AlertToastService Update Toast Failed");
					}
					else
					{
						App.LogDiagnostic("AlertToastService", "Update ToastNotification.Failed fired with null ErrorCode.");
					}
				};

				lock (_syncLock)
				{
					_activeUpdateToast = toast;
				}

				ToastNotifier notifier = ToastNotificationManager.CreateToastNotifier(AppUserModelId);
				notifier.Show(toast);
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "AlertToastService.ShowUpdateToast Failure");
			}
		}

		internal static void ClearUpdateToast()
		{
			if (_isPackaged.Value) return;

			lock (_syncLock)
			{
				_activeUpdateToast = null;
			}

			try
			{
				ToastNotificationManager.History.Remove(UpdateToastTag, UpdateToastGroup, AppUserModelId);
			}
			catch (Exception ex)
			{
				App.LogDiagnostic("AlertToastService", $"ClearUpdateToast failed: {ex.Message}");
			}
		}

		internal static void DispatchActivation(string? invokedArgs)
		{
			var (action, target) = ParseActivationArgs(invokedArgs);
			if (action == ToastActivationAction.None)
			{
				return;
			}

			Action<ToastActivationAction, string?>? handler = null;

			lock (_syncLock)
			{
				DateTime now = DateTime.UtcNow;
				if (_lastActivationArgs == invokedArgs && (now - _lastActivationUtc).TotalMilliseconds < 1000)
				{
					return;
				}

				_lastActivationUtc = now;
				_lastActivationArgs = invokedArgs;

				if (action != ToastActivationAction.DismissUpdateToast)
				{
					handler = _activationHandler;
					if (handler == null)
					{
						_pendingActivationArgs = invokedArgs;
						_hasPendingActivation = true;
						return;
					}
				}
			}

			if (action == ToastActivationAction.DismissUpdateToast)
			{
				ClearUpdateToast();
				return;
			}

			handler?.Invoke(action, target);
		}

		private static (ToastActivationAction Action, string? Target) ParseActivationArgs(string? args)
		{
			ToastActivationAction action = ToastActivationAction.None;
			string? target = null;

			if (string.IsNullOrWhiteSpace(args)) return (action, target);

			string trimmed = args.Trim();
			if (trimmed.Equals("dismiss", StringComparison.OrdinalIgnoreCase))
			{
				return (ToastActivationAction.DismissUpdateToast, null);
			}

			foreach (string pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
			{
				if (pair.StartsWith("action=", StringComparison.OrdinalIgnoreCase))
				{
					string rawAction = pair["action=".Length..];
					if (rawAction.Equals("viewAlerts", StringComparison.OrdinalIgnoreCase))
					{
						action = ToastActivationAction.ViewAlerts;
					}
					else if (rawAction.Equals("openUpdate", StringComparison.OrdinalIgnoreCase))
					{
						action = ToastActivationAction.OpenUpdate;
					}
					else if (rawAction.Equals("dismissUpdateToast", StringComparison.OrdinalIgnoreCase))
					{
						action = ToastActivationAction.DismissUpdateToast;
					}
				}
				else if (pair.StartsWith("location=", StringComparison.OrdinalIgnoreCase))
				{
					string raw = pair["location=".Length..];
					target = string.IsNullOrWhiteSpace(raw) ? null : Uri.UnescapeDataString(raw);
				}
				else if (pair.StartsWith("version=", StringComparison.OrdinalIgnoreCase))
				{
					string raw = pair["version=".Length..];
					target = string.IsNullOrWhiteSpace(raw) ? null : Uri.UnescapeDataString(raw);
				}
			}

			return (action, target);
		}

		private static string? EnsureToastIconFile()
		{
			string targetPath;
			try
			{
				if (_isPackaged.Value)
				{
					targetPath = Path.Combine(global::Windows.Storage.ApplicationData.Current.LocalCacheFolder.Path, "ToastIcon.png");
				}
				else
				{
					targetPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyPeek", "ToastIcon.png");
				}
			}
			catch
			{
				targetPath = Path.Combine(Path.GetTempPath(), "SkyPeek_ToastIcon.png");
			}

			try
			{
				if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 0)
				{
					return targetPath;
				}
			}
			catch { }

			try
			{
				string? dir = Path.GetDirectoryName(targetPath);
				if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

				System.Drawing.Bitmap? sourceBitmap = null;
				void ExtractFromResource()
				{
					var resourceInfo = Application.GetResourceStream(new Uri("pack://application:,,,/IconLogo.ico"));
					if (resourceInfo != null)
					{
						using var stream = resourceInfo.Stream;
						using var rawIcon = new System.Drawing.Icon(stream, 256, 256);
						sourceBitmap = rawIcon.ToBitmap();
					}
				}

				if (Application.Current?.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
				{
					Application.Current.Dispatcher.Invoke(ExtractFromResource);
				}
				else
				{
					ExtractFromResource();
				}

				if (sourceBitmap == null && !string.IsNullOrEmpty(Environment.ProcessPath))
				{
					using var assocIcon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath);
					sourceBitmap = assocIcon?.ToBitmap();
				}

				if (sourceBitmap == null) return null;

				const int iconSize = 128;
				string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";

				try
				{
					using (sourceBitmap)
					using (var resized = new System.Drawing.Bitmap(iconSize, iconSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
					{
						using (var g = System.Drawing.Graphics.FromImage(resized))
						{
							g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
							g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
							g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
							g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
							g.Clear(System.Drawing.Color.Transparent);
							g.DrawImage(sourceBitmap, 0, 0, iconSize, iconSize);
						}

						resized.Save(tempPath, System.Drawing.Imaging.ImageFormat.Png);
					}

					File.Move(tempPath, targetPath, overwrite: true);
					return targetPath;
				}
				finally
				{
					try
					{
						if (File.Exists(tempPath)) File.Delete(tempPath);
					}
					catch { }
				}
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "AlertToastService.EnsureToastIconFile Failure");
				return null;
			}
		}

		private static void EnsureUnpackagedRegistryRegistration(string? iconPath)
		{
			try
			{
				string clsidBraced = $"{{{ActivatorClsid}}}";

				using (RegistryKey aumidKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\AppUserModelId\{AppUserModelId}"))
				{
					aumidKey.SetValue("DisplayName", "SkyPeek", RegistryValueKind.String);
					aumidKey.SetValue("IconBackgroundColor", "0", RegistryValueKind.String);
					aumidKey.SetValue("CustomActivator", clsidBraced, RegistryValueKind.String);

					if (!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath))
					{
						aumidKey.SetValue("IconUri", iconPath, RegistryValueKind.String);
					}
				}

				string? exePath = Environment.ProcessPath;
				if (!string.IsNullOrWhiteSpace(exePath))
				{
					using RegistryKey clsidKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\CLSID\{clsidBraced}\LocalServer32");
					clsidKey.SetValue(string.Empty, $"\"{exePath}\" {ToastActivatedArg}", RegistryValueKind.String);
				}
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "AlertToastService.EnsureUnpackagedRegistryRegistration Failure");
			}
		}

	}

	[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
	[Guid("53E31837-6600-4A81-9395-75CFFE746F94")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	internal partial interface INotificationActivationCallback
	{
		[PreserveSig]
		int Activate(
			string? appUserModelId,
			string? invokedArgs,
			IntPtr data,
			uint dataCount);
	}

	[GeneratedComInterface]
	[Guid("00000001-0000-0000-C000-000000000046")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	internal partial interface IClassFactory
	{
		[PreserveSig]
		int CreateInstance(IntPtr pUnkOuter, in Guid riid, out IntPtr ppvObject);

		[PreserveSig]
		int LockServer([MarshalAs(UnmanagedType.Bool)] bool fLock);
	}

	[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.19041.0")]
	[GeneratedComClass]
	internal sealed partial class NotificationActivationCallback : INotificationActivationCallback
	{
		public int Activate(string? appUserModelId, string? invokedArgs, IntPtr data, uint dataCount)
		{
			try
			{
				AlertToastService.DispatchActivation(invokedArgs);
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "NotificationActivationCallback.Activate Failure");
			}
			return 0;
		}
	}

	[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.19041.0")]
	[GeneratedComClass]
	internal sealed partial class NotificationActivatorClassFactory(NotificationActivationCallback callback, StrategyBasedComWrappers comWrappers) : IClassFactory
	{
		private readonly NotificationActivationCallback _callback = callback;
		private readonly StrategyBasedComWrappers _comWrappers = comWrappers;

		public int CreateInstance(IntPtr pUnkOuter, in Guid riid, out IntPtr ppvObject)
		{
			ppvObject = IntPtr.Zero;
			if (pUnkOuter != IntPtr.Zero)
			{
				return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION
			}

			try
			{
				IntPtr callbackUnknown = _comWrappers.GetOrCreateComInterfaceForObject(_callback, CreateComInterfaceFlags.None);
				try
				{
					return Marshal.QueryInterface(callbackUnknown, in riid, out ppvObject);
				}
				finally
				{
					Marshal.Release(callbackUnknown);
				}
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "NotificationActivatorClassFactory.CreateInstance Failure");
				return unchecked((int)0x80004005); // E_FAIL
			}
		}

		public int LockServer(bool fLock) => 0;
	}
}