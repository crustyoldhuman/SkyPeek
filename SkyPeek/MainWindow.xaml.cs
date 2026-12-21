/*
 * SkyPeek
 * Copyright (C) 2026 Kevin Stanislawski
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SkyPeek
{
	/// <summary>
	/// Interaction logic for MainWindow.xaml
	/// </summary>
	[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.19041.0")]
	public partial class MainWindow : Window
	{
		private static readonly System.Net.Http.HttpClient _pingClient = new() { Timeout = System.TimeSpan.FromSeconds(3) };
		private bool _isBootLoading = true;
		private bool _isOffline = false;
		private NetworkFailureType _connectionFailureType = NetworkFailureType.None;
		public static bool IsUpdateAvailable { get; internal set; } = false;
		public static string LatestUpdateVersion { get; internal set; } = "";
		public CachedWeatherData? CurrentWeather { get; private set; }

		private bool _isRefreshingCache = false;

		private DateTime _lastGlobalRefresh = DateTime.MinValue;

		private static bool HasActiveNetworkInterface()
		{
			try
			{
				if (!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable()) return false;

				return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
					.Any(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
						   && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback
						   && n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Tunnel
						   && n.GetIPProperties().GatewayAddresses.Any(g => g.Address != null && !g.Address.Equals(System.Net.IPAddress.Any) && !g.Address.Equals(System.Net.IPAddress.IPv6Any)));
			}
			catch
			{
				return false;
			}
		}

		private static async System.Threading.Tasks.Task<bool> IsNetworkConnectedAsync()
		{
			try
			{
				if (!HasActiveNetworkInterface()) return false;

				using var res = await _pingClient.GetAsync("http://clients3.google.com/generate_204");
				return res.IsSuccessStatusCode || res.StatusCode == System.Net.HttpStatusCode.NoContent;
			}
			catch
			{
				return false;
			}
		}

		private readonly record struct ExceptionNetworkProfile(
			bool HasAccessDenied,
			bool HasTlsFailure,
			bool HasTimeoutOrCancel,
			bool HasConnectionBlockedOrReset,
			bool HasDnsOrNetworkUnreachable,
			bool HasHttpStatusCode,
			bool HasNullStatusHttpException);

		private static ExceptionNetworkProfile InspectNetworkException(System.Exception? root)
		{
			if (root == null) return default;

			bool hasAccessDenied = false;
			bool hasTlsFailure = false;
			bool hasTimeoutOrCancel = false;
			bool hasConnectionBlockedOrReset = false;
			bool hasDnsOrNetworkUnreachable = false;
			bool hasHttpStatusCode = false;
			bool hasNullStatusHttpException = false;

			System.Collections.Generic.Queue<System.Exception> queue = new();
			queue.Enqueue(root);

			while (queue.Count > 0)
			{
				var current = queue.Dequeue();

				if (current is System.AggregateException agg)
				{
					foreach (var inner in agg.InnerExceptions) queue.Enqueue(inner);
				}
				else if (current.InnerException != null)
				{
					queue.Enqueue(current.InnerException);
				}

				if (current is System.Net.Sockets.SocketException sockEx)
				{
					switch (sockEx.SocketErrorCode)
					{
						case System.Net.Sockets.SocketError.AccessDenied:
							hasAccessDenied = true;
							break;
						case System.Net.Sockets.SocketError.TimedOut:
							hasTimeoutOrCancel = true;
							break;
						case System.Net.Sockets.SocketError.ConnectionRefused:
						case System.Net.Sockets.SocketError.ConnectionReset:
						case System.Net.Sockets.SocketError.ConnectionAborted:
							hasConnectionBlockedOrReset = true;
							break;
						case System.Net.Sockets.SocketError.HostNotFound:
						case System.Net.Sockets.SocketError.TryAgain:
						case System.Net.Sockets.SocketError.NoData:
						case System.Net.Sockets.SocketError.NetworkUnreachable:
						case System.Net.Sockets.SocketError.HostUnreachable:
						case System.Net.Sockets.SocketError.NetworkDown:
							hasDnsOrNetworkUnreachable = true;
							break;
					}
				}
				else if (current is System.Security.Authentication.AuthenticationException)
				{
					hasTlsFailure = true;
				}
				else if (current is System.TimeoutException || current is System.Threading.Tasks.TaskCanceledException || current is System.OperationCanceledException)
				{
					hasTimeoutOrCancel = true;
				}
				else if (current is System.Net.Http.HttpRequestException httpEx)
				{
					if (httpEx.StatusCode.HasValue)
					{
						hasHttpStatusCode = true;
					}
					else
					{
						hasNullStatusHttpException = true;
					}

					if (httpEx.HttpRequestError == System.Net.Http.HttpRequestError.NameResolutionError)
					{
						hasDnsOrNetworkUnreachable = true;
					}
				}
			}

			return new(
				hasAccessDenied,
				hasTlsFailure,
				hasTimeoutOrCancel,
				hasConnectionBlockedOrReset,
				hasDnsOrNetworkUnreachable,
				hasHttpStatusCode,
				hasNullStatusHttpException);
		}

		private static NetworkFailureType ClassifyNetworkFailure(System.Exception? apiException, System.Exception? pingException, bool pingSucceeded, bool hasLocalInterface)
		{
			var apiInfo = InspectNetworkException(apiException);
			var pingInfo = InspectNetworkException(pingException);

			if (apiInfo.HasAccessDenied || pingInfo.HasAccessDenied)
			{
				return NetworkFailureType.FirewallOrAntivirusBlocked;
			}

			if (hasLocalInterface && apiInfo.HasTlsFailure)
			{
				return NetworkFailureType.FirewallOrAntivirusBlocked;
			}

			if (!hasLocalInterface)
			{
				return NetworkFailureType.Offline;
			}

			if (!pingSucceeded)
			{
				if (apiInfo.HasDnsOrNetworkUnreachable || pingInfo.HasDnsOrNetworkUnreachable)
				{
					return NetworkFailureType.Offline;
				}

				bool apiBlockedOrTimedOut = apiInfo.HasTimeoutOrCancel || apiInfo.HasConnectionBlockedOrReset || apiInfo.HasNullStatusHttpException;
				bool pingBlockedOrTimedOut = pingInfo.HasTimeoutOrCancel || pingInfo.HasConnectionBlockedOrReset || pingInfo.HasNullStatusHttpException;

				if (apiBlockedOrTimedOut && pingBlockedOrTimedOut)
				{
					return NetworkFailureType.FirewallOrAntivirusBlocked;
				}

				return NetworkFailureType.Offline;
			}

			if (apiInfo.HasHttpStatusCode)
			{
				return NetworkFailureType.ApiUnreachable;
			}

			if (apiInfo.HasConnectionBlockedOrReset || apiInfo.HasTimeoutOrCancel)
			{
				return NetworkFailureType.FirewallOrAntivirusBlocked;
			}

			return NetworkFailureType.ApiUnreachable;
		}

		private void ClearConnectionFailureState()
		{
			_isOffline = false;
			_connectionFailureType = NetworkFailureType.None;
			_recoveryTimer.Stop();
			_apiRecoveryTimer.Stop();
			_slideoutInstance?.ViewModel.ConnectionFailureType = NetworkFailureType.None;
		}

		private static void EnsureValidHomeLocation()
		{
			bool repaired = false;

			lock (AppConfig.Current.ConfigLock)
			{
				if (AppConfig.Current.SavedLocations == null)
				{
					AppConfig.Current.SavedLocations = [];
					repaired = true;
				}

				if (AppConfig.Current.SavedLocations.RemoveAll(l => l == null || string.IsNullOrWhiteSpace(l.City)) > 0)
				{
					repaired = true;
				}

				AppConfig.Current.City = AppConfig.Current.City?.Trim() ?? "";
				AppConfig.Current.State = AppConfig.Current.State?.Trim() ?? "";
				AppConfig.Current.Country = AppConfig.Current.Country?.Trim() ?? "";

				if (string.IsNullOrWhiteSpace(AppConfig.Current.City))
				{
					if (AppConfig.Current.SavedLocations.Count > 0)
					{
						var fallback = AppConfig.Current.SavedLocations[0];
						AppConfig.Current.City = fallback.City;
						AppConfig.Current.State = fallback.State;
						AppConfig.Current.Country = fallback.Country;
					}
					else
					{
						AppConfig.Current.City = "Chicago";
						AppConfig.Current.State = "Illinois";
						AppConfig.Current.Country = "USA";
					}
					repaired = true;
				}

				var existingHome = AppConfig.Current.SavedLocations.Find(l =>
					l.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) &&
					l.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase) &&
					l.Country.Equals(AppConfig.Current.Country, System.StringComparison.OrdinalIgnoreCase))
					?? AppConfig.Current.SavedLocations.Find(l =>
					l.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) &&
					l.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase));

				if (existingHome == null)
				{
					AppConfig.Current.SavedLocations.Add(new SavedLocation
					{
						City = AppConfig.Current.City,
						State = AppConfig.Current.State,
						Country = AppConfig.Current.Country
					});
					repaired = true;
				}
				else if (AppConfig.Current.City != existingHome.City ||
					AppConfig.Current.State != existingHome.State ||
					AppConfig.Current.Country != existingHome.Country)
				{
					AppConfig.Current.City = existingHome.City;
					AppConfig.Current.State = existingHome.State;
					AppConfig.Current.Country = existingHome.Country;
					repaired = true;
				}
			}

			if (repaired)
			{
				SettingsManager.Save();
			}
		}

		public async System.Threading.Tasks.Task RefreshAllLocationsCacheAsync(bool forceRefresh = false, [System.Runtime.CompilerServices.CallerMemberName] string _2 = "")
		{

			if (!forceRefresh && Math.Abs((DateTime.Now - _lastGlobalRefresh).TotalSeconds) < 15)
			{
				return;
			}

			if (_isRefreshingCache) return;
			_lastGlobalRefresh = DateTime.Now;
			_isRefreshingCache = true;

			try
			{
				EnsureValidHomeLocation();

				System.Collections.Generic.List<SavedLocation> currentLocations;
				lock (AppConfig.Current.ConfigLock)
				{
					currentLocations = [.. AppConfig.Current.SavedLocations];
				}

				int interval = AppConfig.Current.RefreshInterval > 0 ? AppConfig.Current.RefreshInterval : 15;
				System.Collections.Generic.List<SavedLocation> locationsToFetch = [];
				System.Collections.Generic.List<double> lats = [];
				System.Collections.Generic.List<double> lons = [];
				System.Collections.Generic.List<string> displayCities = [];

				foreach (var loc in currentLocations)
				{
					string key = loc.DisplayName;
					bool isHome = loc.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) && loc.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase);

					if (!forceRefresh && AppConfig.Current.WeatherCache.TryGetValue(key, out var cachedData) && Math.Abs((DateTime.Now - cachedData.LastUpdated).TotalMinutes) < (interval - 1))
					{
						if (isHome) ApplyWeatherToUI(cachedData, key, false);
						continue;
					}

					var coords = await WeatherService.GetCoordinatesAsync(loc.City, loc.State, loc.Country);
					if (coords != null)
					{
						locationsToFetch.Add(loc);
						lats.Add(coords.Value.Latitude);
						lons.Add(coords.Value.Longitude);
						displayCities.Add(loc.City);

						if (isHome && _slideoutInstance != null && !_isBootLoading)
						{
							_slideoutInstance.ShowLoadingState();
						}
					}
					else if (isHome)
					{
						_ = HandleFetchFailureAsync(loc.City, loc.State);
					}
				}

				System.Collections.Generic.List<string> locationsWithNewAlerts = [];
				System.Collections.Generic.List<string> newAlertScopedIds = [];
				bool allNewAlertsHaveExpiry = true;
				DateTimeOffset? maxNewAlertExpiresUtc = null;

				if (locationsToFetch.Count > 0)
				{
					var bulkResults = await WeatherService.GetWeatherBulkAsync(lats, lons, displayCities, AppConfig.Current.UseCelsius, AppConfig.Current.Use24HourClock, AppConfig.Current.FlipWindArrow, AppConfig.Current.UseKph, AppConfig.Current.UseCm);

					for (int i = 0; i < locationsToFetch.Count; i++)
					{
						var loc = locationsToFetch[i];
						string key = loc.DisplayName;
						bool isHome = loc.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) && loc.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase);

						if (i < bulkResults.Count && bulkResults[i] != null)
						{
							var data = bulkResults[i];
							int alertFilterLevel = loc.AlertFilterLevel;

							bool hasNewAlert = false;
							if (AppConfig.Current.EnableWeatherAlerts && alertFilterLevel > 0)
							{
								data.AlertsData = await AlertService.GetAlertsAsync(data.Latitude, data.Longitude, loc.City, loc.Country, [.. AppConfig.Current.DismissedAlerts], alertFilterLevel);
								lock (AppConfig.Current.ConfigLock)
								{
									foreach (var alert in data.AlertsData)
									{
										if (alert.IsExpired) continue;
										string playedKey = $"{loc.DisplayName}_{alert.Id}";
										if (AppConfig.Current.PlayedAlerts.Add(playedKey))
										{
											hasNewAlert = true;
											newAlertScopedIds.Add(playedKey);
											if (alert.ExpiresUtc.HasValue)
											{
												if (!maxNewAlertExpiresUtc.HasValue || alert.ExpiresUtc.Value > maxNewAlertExpiresUtc.Value)
												{
													maxNewAlertExpiresUtc = alert.ExpiresUtc.Value;
												}
											}
											else
											{
												allNewAlertsHaveExpiry = false;
											}
										}
									}
								}
								if (hasNewAlert)
								{
									SettingsManager.Save();
									if (!locationsWithNewAlerts.Contains(loc.DisplayName))
									{
										locationsWithNewAlerts.Add(loc.DisplayName);
									}
								}
							}

							lock (AppConfig.Current.ConfigLock)
							{
								AppConfig.Current.WeatherCache[key] = data;
							}

							if (AppConfig.Current.EnableWeatherAlerts)
							{
								Application.Current.Dispatcher.Invoke(() =>
								{
									lock (AppConfig.Current.ConfigLock)
									{
										_slideoutInstance?.ViewModel.AlertState.RebuildGlobalAlerts(AppConfig.Current.SavedLocations, AppConfig.Current.WeatherCache);
									}
								});

								if (hasNewAlert && AppConfig.Current.EnableAlertTone && loc.AlertFilterLevel > 0 && loc.PlayAlertTone)
								{
									_ = AudioService.PlayAlertToneAsync(AppConfig.Current.SelectedAlertTone, AppConfig.Current.AlertVolume, 1);
								}
							}

							if (isHome)
							{
								Application.Current.Dispatcher.Invoke(ClearConnectionFailureState);
								ApplyWeatherToUI(data, key, false);
							}
						}
						else if (isHome)
						{
							App.LogDiagnostic("RefreshAllLocationsCacheAsync", $"Bulk weather result missing or null for home location '{loc.City}, {loc.State}'.");
							_ = HandleFetchFailureAsync(loc.City, loc.State);
						}
					}
				}

				Application.Current.Dispatcher.Invoke(() =>
				{
					lock (AppConfig.Current.ConfigLock)
					{
						_slideoutInstance?.ViewModel.AlertState.RebuildGlobalAlerts(AppConfig.Current.SavedLocations, AppConfig.Current.WeatherCache);
					}
				});

				if (AppConfig.Current.EnableWeatherAlerts && AppConfig.Current.EnableSystemAlertNotifications && locationsWithNewAlerts.Count > 0)
				{
					ShowAlertNotification(locationsWithNewAlerts, newAlertScopedIds, allNewAlertsHaveExpiry ? maxNewAlertExpiresUtc : null);
				}
			}
			catch (System.Exception ex)
			{
				App.LogCrash(ex, "RefreshAllLocationsCacheAsync API Failure");
				_ = HandleFetchFailureAsync(AppConfig.Current.City, AppConfig.Current.State, ex);
			}
			finally
			{
				_isRefreshingCache = false;
			}
		}

		private async System.Threading.Tasks.Task HandleFetchFailureAsync(string city, string state, System.Exception? apiException = null)
		{
			bool hasLocalInterface = HasActiveNetworkInterface();
			bool pingSucceeded = false;
			System.Exception? pingException = null;

			if (hasLocalInterface)
			{
				try
				{
					using var res = await _pingClient.GetAsync("http://clients3.google.com/generate_204");
					pingSucceeded = res.IsSuccessStatusCode || res.StatusCode == System.Net.HttpStatusCode.NoContent;
				}
				catch (System.Exception ex)
				{
					pingException = ex;
					App.LogCrash(ex, "HandleFetchFailureAsync Connectivity Ping Failure");
				}
			}

			NetworkFailureType failureType = ClassifyNetworkFailure(apiException, pingException, pingSucceeded, hasLocalInterface);

			App.LogDiagnostic("NetworkFailureClassification",
				$"Classified as {failureType} for '{city}', '{state}' (HasLocalInterface={hasLocalInterface}, PingSucceeded={pingSucceeded}, ApiException={apiException?.GetType().Name ?? "None"}, PingException={pingException?.GetType().Name ?? "None"})");

			Application.Current.Dispatcher.Invoke(() =>
			{
				_updateTimer.Stop();
				_isOffline = failureType == NetworkFailureType.Offline;
				_connectionFailureType = failureType;

				bool isHome = city.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) && state.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase);

				if (_slideoutInstance != null && (isHome || failureType == NetworkFailureType.FirewallOrAntivirusBlocked))
				{
					_slideoutInstance.ViewModel.ConnectionFailureType = failureType;
				}

				if (isHome)
				{
					_isBootLoading = false;
					SavedLocation? homeLoc;
					lock (AppConfig.Current.ConfigLock)
					{
						homeLoc = AppConfig.Current.SavedLocations.Find(l => l.City.Equals(city, System.StringComparison.OrdinalIgnoreCase) && l.State.Equals(state, System.StringComparison.OrdinalIgnoreCase));
					}

					if (failureType == NetworkFailureType.Offline)
					{
						if (!_recoveryTimer.IsEnabled) _recoveryTimer.Start();

						if (homeLoc != null && AppConfig.Current.WeatherCache.TryGetValue(homeLoc.DisplayName, out var data))
						{
							ApplyWeatherToUI(data, homeLoc.DisplayName, false);
						}
						else
						{
							UpdateTrayIcon("Off");
							try { TrayIcon.ToolTipText = "Waiting for connection..."; } catch { }
						}
					}
					else
					{
						if (!pingSucceeded)
						{
							if (!_recoveryTimer.IsEnabled) _recoveryTimer.Start();
						}
						else
						{
							if (!_apiRecoveryTimer.IsEnabled) _apiRecoveryTimer.Start();
						}

						if (homeLoc != null && AppConfig.Current.WeatherCache.TryGetValue(homeLoc.DisplayName, out var data))
						{
							ApplyWeatherToUI(data, homeLoc.DisplayName, false);
						}
						else
						{
							UpdateTrayIcon("ERR");
							string tooltip = failureType == NetworkFailureType.FirewallOrAntivirusBlocked
								? "Weather services blocked or unreachable"
								: "Weather API unreachable";
							try { TrayIcon.ToolTipText = tooltip; } catch { }
						}
					}
				}
			});
		}

		public void ApplyWeatherToUI(CachedWeatherData data, string displayCity, bool showLoading = false)
		{
			CurrentWeather = data;
			_isBootLoading = false;

			RefreshTrayIcon(debounced: true);

			if (_slideoutInstance != null)
			{
				_slideoutInstance.ViewModel.PrecipUnit = AppConfig.Current.UseCm ? "cm" : "in";
				_slideoutInstance.ViewModel.PrecipUnitShort = AppConfig.Current.UseCm ? "cm" : "\"";
				_slideoutInstance.ViewModel.UseAnimatedIcons = AppConfig.Current.UseAnimatedIcons;
				_slideoutInstance.UpdateWeatherUI(data, displayCity, AppConfig.Current.FlipWindArrow, showLoading, _isOffline, _apiRecoveryTimer.IsEnabled, _connectionFailureType);
				_slideoutInstance.RefreshSavedLocations();
			}
		}

		private readonly System.Windows.Threading.DispatcherTimer _updateTimer = new();
		private readonly System.Windows.Threading.DispatcherTimer _recoveryTimer = new();
		private readonly System.Windows.Threading.DispatcherTimer _apiRecoveryTimer = new();
		private readonly System.Windows.Threading.DispatcherTimer _trayDebounceTimer = new();
		private bool _isRecovering = false;
		private bool _isApiRecovering = false;

		private void LoadSettings()
		{
			if (!AlertToastService.IsPackaged)
			{
				if (!string.IsNullOrEmpty(AppConfig.Current.KnownUpdateVersion) && AppConfig.Current.KnownUpdateVersion != AppConfig.Current.LastDismissedUpdateVersion)
				{
					if (Version.TryParse(AppConfig.Current.KnownUpdateVersion, out Version? knownVer))
					{
						var currentVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
						if (currentVersion != null && knownVer > currentVersion)
						{
							LatestUpdateVersion = AppConfig.Current.KnownUpdateVersion;
							IsUpdateAvailable = true;
						}
						else
						{
							AlertToastService.ClearUpdateToast();
						}
					}
				}
				else if (!string.IsNullOrEmpty(AppConfig.Current.KnownUpdateVersion))
				{
					AlertToastService.ClearUpdateToast();
				}

				if (!AppConfig.Current.EnableSystemAlertNotifications)
				{
					AlertToastService.ClearUpdateToast();
				}
			}

			EnsureValidHomeLocation();

			if (_slideoutInstance is not null)
			{
				_slideoutInstance.ViewModel.UI_Scale = AppConfig.Current.SlideoutScale;
				_slideoutInstance.RefreshSavedLocations();
				_slideoutInstance.PreferTenDayAgenda = AppConfig.Current.PreferTenDayAgenda;
				_slideoutInstance.PreferHourlyAgendaView = AppConfig.Current.PreferHourlyAgendaView;
				_slideoutInstance.ApplyDefaultView(AppConfig.Current.DefaultView);
				UpdateSlideoutAlertsVisibility();
				_slideoutInstance.ApplyLoadedManagerLocations();
			}

			SettingsManager.SetStartup(AppConfig.Current.StartOnBoot);
			ApplyHotkeyRegistration();
			RefreshTrayIcon(debounced: true);
#if !DEBUG
            _ = PerformInitialBootSequenceAsync();
#else
			_isBootLoading = false;
			SavedLocation? homeLoc;
			lock (AppConfig.Current.ConfigLock)
			{
				homeLoc = AppConfig.Current.SavedLocations.Find(l => l.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) && l.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase));
			}
			if (homeLoc != null && AppConfig.Current.WeatherCache.TryGetValue(homeLoc.DisplayName, out var data))
			{
				ApplyWeatherToUI(data, homeLoc.DisplayName, false);
			}
			else if (_slideoutInstance != null)
			{
				Application.Current.Dispatcher.Invoke(() => {
					_slideoutInstance.ViewModel.IsLoading = false;
					_slideoutInstance.LoadingView.Opacity = 0.0;
					_slideoutInstance.LoadingView.IsHitTestVisible = false;
					_slideoutInstance.ContentContainer.Opacity = 1.0;
					_slideoutInstance.ContentContainer.IsHitTestVisible = true;
					_slideoutInstance.TabArea.Opacity = 1.0;
					_slideoutInstance.TabArea.IsHitTestVisible = true;
				});
			}
#endif
		}

		private async System.Threading.Tasks.Task PerformInitialBootSequenceAsync()
		{
			bool isFreshInstall;
			lock (AppConfig.Current.ConfigLock)
			{
				isFreshInstall = AppConfig.Current.SavedLocations.Count == 1 && AppConfig.Current.SavedLocations[0].City == "Chicago" && AppConfig.Current.SavedLocations[0].State == "Illinois";
			}

			if (!AppConfig.Current.HasSeenTrayBalloon)
			{
				AppConfig.Current.HasSeenTrayBalloon = true;
				SettingsManager.Save();

				_ = System.Threading.Tasks.Task.Delay(1500).ContinueWith(_ =>
				{
					Application.Current.Dispatcher.Invoke(() =>
					{
						if (_slideoutInstance != null && !_slideoutInstance.IsOpen)
						{
							ToggleSlideout(fromHotkey: false);
						}
					});
				});
			}

			if (!AlertToastService.IsPackaged)
			{
				_ = CheckForUpdatesAsync();
			}

			if (isFreshInstall)
			{
				if (AppConfig.Current.UseWindowsLocation)
				{
					await SyncWindowsLocationAsync();
				}

				SavedLocation? winLoc;
				lock (AppConfig.Current.ConfigLock)
				{
					winLoc = AppConfig.Current.SavedLocations.Find(l => l.IsWindowsLocation);
				}

				bool winLocValid = false;
				if (winLoc != null && !string.IsNullOrWhiteSpace(winLoc.City))
				{
					try
					{
						winLocValid = (await WeatherService.GetCoordinatesAsync(winLoc.City, winLoc.State, winLoc.Country)) != null;
					}
					catch (System.Exception ex)
					{
						App.LogCrash(ex, "PerformInitialBootSequenceAsync WinLoc Validation Failure");
					}
				}

				(string City, string State, string Country)? ipLoc = null;
				if (!winLocValid)
				{
					ipLoc = await WeatherService.GetIpLocationAsync();
				}

				bool ipLocValid = false;
				if (!winLocValid && ipLoc.HasValue && !string.IsNullOrWhiteSpace(ipLoc.Value.City))
				{
					try
					{
						ipLocValid = (await WeatherService.GetCoordinatesAsync(ipLoc.Value.City, ipLoc.Value.State, ipLoc.Value.Country)) != null;
					}
					catch (System.Exception ex)
					{
						App.LogCrash(ex, "PerformInitialBootSequenceAsync IpLoc Validation Failure");
					}
				}

				lock (AppConfig.Current.ConfigLock)
				{
					if (winLoc != null && winLocValid)
					{
						AppConfig.Current.SavedLocations.RemoveAll(l => l.City == "Chicago" && l.State == "Illinois" && !l.IsWindowsLocation);
						AppConfig.Current.City = winLoc.City;
						AppConfig.Current.State = winLoc.State;
						AppConfig.Current.Country = winLoc.Country;
					}
					else
					{
						if (winLoc != null && winLoc.AddedByGps)
						{
							AppConfig.Current.SavedLocations.Remove(winLoc);
						}

						if (ipLocValid && ipLoc.HasValue)
						{
							AppConfig.Current.SavedLocations.RemoveAll(l => l.City == "Chicago" && l.State == "Illinois");
							AppConfig.Current.SavedLocations.Add(new SavedLocation { City = ipLoc.Value.City, State = ipLoc.Value.State, Country = ipLoc.Value.Country });
							AppConfig.Current.City = ipLoc.Value.City;
							AppConfig.Current.State = ipLoc.Value.State;
							AppConfig.Current.Country = ipLoc.Value.Country;
						}
						else if (winLoc != null || ipLoc.HasValue)
						{
							App.LogDiagnostic("PerformInitialBootSequenceAsync", $"Detected location could not be geocoded (WinLoc='{winLoc?.City}, {winLoc?.State}', IpLoc='{ipLoc?.City}, {ipLoc?.State}'); retaining fallback home location.");
						}
					}
				}
				EnsureValidHomeLocation();
				SettingsManager.Save();

				if (_slideoutInstance != null)
				{
					Application.Current.Dispatcher.Invoke(() => _slideoutInstance.RefreshSavedLocations());
				}
			}
			else
			{
				if (AppConfig.Current.UseWindowsLocation)
				{
					_ = SyncWindowsLocationAsync();
				}
			}

			await RefreshAllLocationsCacheAsync(false);
		}

		// Interop calls moved to NativeMethods class to bypass WPF source generator bug

		private const int GWL_EXSTYLE = -20;
		private const int WS_EX_TOOLWINDOW = 0x00000080;
		private const int HOTKEY_ID = 9000;
		private const int WM_HOTKEY = 0x0312;
		private const int WM_ACTIVATE = 0x0006;
		private const int WA_INACTIVE = 0;

		private uint _taskbarCreatedMessageId;
		private System.IntPtr _windowHandle;
		private System.Windows.Interop.HwndSource? _source;

		[System.Runtime.InteropServices.LibraryImport("user32.dll")]
		private static partial short GetAsyncKeyState(int vKey);

		private bool _hasActiveAlertNotification = false;
		private readonly System.Collections.Generic.HashSet<string> _notifiedAlertScopedIds = [];

		private readonly SecondaryViews? _slideoutInstance;
		public static System.Collections.Generic.HashSet<string> PlayedAlerts => AppConfig.Current.PlayedAlerts;

		public MainWindow()
		{
			SettingsManager.Load();
			AppConfig.Current.PlayedAlerts ??= [];
			ApplyGlobalTheme();

			InitializeComponent();

			TrayIcon.TrayIcon.MessageWindow.KeyboardEventReceived += (_, _) =>
			{
				bool appsKeyHardwareTriggered = GetAsyncKeyState(0x5D) != 0;

				Application.Current.Dispatcher.InvokeAsync(() =>
				{
					bool isShiftF10 = (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.LeftShift) || System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.RightShift)) &&
									  System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.F10);

					bool isRightClick = isShiftF10 ||
										System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Apps) ||
										appsKeyHardwareTriggered;

					bool isActionKey = System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Enter) ||
									   System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Space);

					if (isRightClick || isActionKey)
					{
						if (isRightClick)
						{
							TrayIcon_TrayRightMouseUp(this, new RoutedEventArgs());
						}
						else
						{
							ToggleSlideout(fromHotkey: false);
						}
					}
				});
			};

			AlertToastService.SetActivationHandler(HandleAlertToastActivated);

			System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += NetworkChange_NetworkAvailabilityChanged;
			System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += NetworkChange_NetworkAddressChanged;
			_trayDebounceTimer.Interval = System.TimeSpan.FromMilliseconds(300);
			_trayDebounceTimer.Tick += (s, e) =>
			{
				_trayDebounceTimer.Stop();
				RefreshTrayIcon(debounced: true);
			};

			_slideoutInstance = new SecondaryViews();
			_slideoutInstance.ViewModel.AlertState.OnAlertsRebuilt += ReconcileAlertNotificationState;

			_slideoutInstance.IsOpenChanged += async (s, isOpen) =>
			{
				if (!isOpen) // Reset the view to Home silently in the background right after it hides
				{
					await System.Threading.Tasks.Task.Delay(2000);
					if (_slideoutInstance.IsOpen) return;

					if (_isBootLoading || _isRefreshingCache) return; // Prevent overwriting the boot loading screen with stale cache data

					SavedLocation? homeLoc;
					lock (AppConfig.Current.ConfigLock)
					{
						homeLoc = AppConfig.Current.SavedLocations.Find(l => l.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) && l.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase));
					}
					if (homeLoc != null && (_slideoutInstance.IsViewingTemporaryLocation || _slideoutInstance.ViewModel.SelectedLocationName != homeLoc.DisplayName))
					{
						_slideoutInstance.IsViewingTemporaryLocation = false;
						if (AppConfig.Current.WeatherCache.TryGetValue(homeLoc.DisplayName, out var data))
						{
							ApplyWeatherToUI(data, homeLoc.DisplayName, false);
						}
						else
						{
							_slideoutInstance.ViewModel.IsLoading = true;
#if !DEBUG
                            _ = FetchWeatherByLocation(homeLoc.City, homeLoc.State, homeLoc.Country, false, false);
#endif
						}
						_slideoutInstance.ViewModel.SelectedLocationName = homeLoc.DisplayName;
						_slideoutInstance.RefreshSavedLocations();
					}
				}
			};

			_slideoutInstance.AlertDismissed += (s, alertId) =>
			{
				DismissAlertsByIds([alertId]);
			};

			LoadSettings();
			SetupTimer();

			SavedLocation? homeLoc;
			lock (AppConfig.Current.ConfigLock)
			{
				homeLoc = AppConfig.Current.SavedLocations.Find(l => l.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) && l.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase));
			}
			if (homeLoc != null && AppConfig.Current.WeatherCache.TryGetValue(homeLoc.DisplayName, out var cachedData))
			{
				double intervalMinutes = AppConfig.Current.RefreshInterval > 0 ? AppConfig.Current.RefreshInterval : 15;
				System.TimeSpan standardInterval = System.TimeSpan.FromMinutes(intervalMinutes);
				System.TimeSpan elapsed = DateTime.Now - cachedData.LastUpdated;

				if (elapsed > System.TimeSpan.Zero && elapsed < standardInterval)
				{
					_updateTimer.Interval = standardInterval - elapsed;
				}
			}

			Microsoft.Win32.SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
			Microsoft.Win32.SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;
		}

		private void SystemEvents_PowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
		{
			if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
			{
				Application.Current.Dispatcher.Invoke(() => _updateTimer.Stop());
			}
			else if (e.Mode == Microsoft.Win32.PowerModes.Resume)
			{
				System.Threading.Tasks.Task.Delay(2000).ContinueWith(_ =>
				{
					Application.Current.Dispatcher.Invoke(ResumeTimersAndSync);
				});
			}
		}

		private void SystemEvents_SessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
		{
			if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock)
			{
				System.Threading.Tasks.Task.Delay(2000).ContinueWith(_ =>
				{
					Application.Current.Dispatcher.Invoke(ResumeTimersAndSync);
				});
			}
		}

		private void ResumeTimersAndSync()
		{
			_updateTimer.Stop();

			double intervalMinutes = AppConfig.Current.RefreshInterval > 0 ? AppConfig.Current.RefreshInterval : 15;
			System.TimeSpan standardInterval = System.TimeSpan.FromMinutes(intervalMinutes);

			SavedLocation? homeLoc;
			lock (AppConfig.Current.ConfigLock)
			{
				homeLoc = AppConfig.Current.SavedLocations.Find(l => l.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) && l.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase));
			}

			DateTime lastUpdated = DateTime.MinValue;
			if (homeLoc != null && AppConfig.Current.WeatherCache.TryGetValue(homeLoc.DisplayName, out var cachedData))
			{
				lastUpdated = cachedData.LastUpdated;
			}
			else if (!AppConfig.Current.WeatherCache.IsEmpty)
			{
				lastUpdated = System.Linq.Enumerable.First(AppConfig.Current.WeatherCache.Values).LastUpdated;
			}
			else
			{
				lastUpdated = _lastGlobalRefresh;
			}

			System.TimeSpan elapsed = DateTime.Now - lastUpdated;
			if (elapsed < System.TimeSpan.Zero) elapsed = System.TimeSpan.Zero; // Guard against system clock rollback

			if (lastUpdated == DateTime.MinValue || elapsed >= standardInterval)
			{
				SetupTimer();
#if !DEBUG
                _ = SyncWindowsLocationAsync();
                _ = RefreshAllLocationsCacheAsync(true);
#endif
			}
			else
			{
				System.TimeSpan remaining = standardInterval - elapsed;
				if (remaining.TotalMilliseconds < 1000) remaining = System.TimeSpan.FromSeconds(1);

				_updateTimer.Interval = remaining;
				_updateTimer.Start();
			}
		}

		public void SetupTimer()
		{
			_updateTimer.Stop();
			_updateTimer.Interval = System.TimeSpan.FromMinutes(AppConfig.Current.RefreshInterval > 0 ? AppConfig.Current.RefreshInterval : 15);

			_updateTimer.Tick -= UpdateTimer_Tick;
			_updateTimer.Tick += UpdateTimer_Tick;
			_updateTimer.Start();

			_recoveryTimer.Interval = System.TimeSpan.FromSeconds(5);
			_recoveryTimer.Tick -= RecoveryTimer_Tick;
			_recoveryTimer.Tick += RecoveryTimer_Tick;

			_apiRecoveryTimer.Interval = System.TimeSpan.FromMinutes(1);
			_apiRecoveryTimer.Tick -= ApiRecoveryTimer_Tick;
			_apiRecoveryTimer.Tick += ApiRecoveryTimer_Tick;
		}

		private async void RecoveryTimer_Tick(object? sender, System.EventArgs e)
		{
			if (_isRecovering) return;
			_isRecovering = true;
			try
			{
				using var response = await _pingClient.GetAsync("http://clients3.google.com/generate_204");

				if (response.IsSuccessStatusCode || response.StatusCode == System.Net.HttpStatusCode.NoContent)
				{
					Application.Current.Dispatcher.Invoke(() =>
					{
						_isOffline = false;
						if (_connectionFailureType == NetworkFailureType.Offline)
						{
							_connectionFailureType = NetworkFailureType.None;
							_slideoutInstance?.ViewModel.ConnectionFailureType = NetworkFailureType.None;
						}
						_recoveryTimer.Stop();
						ResumeTimersAndSync(); // Recalculates the refresh delta immediately upon ISP restoration
						RefreshTrayIcon(debounced: true);
					});
				}
			}
			catch { }
			finally
			{
				_isRecovering = false;
			}
		}

		private async void ApiRecoveryTimer_Tick(object? sender, System.EventArgs e)
		{
			if (_isApiRecovering) return;
			_isApiRecovering = true;
			try
			{
				if (await WeatherService.PingApiAsync())
				{
					Application.Current.Dispatcher.Invoke(() =>
					{
						ClearConnectionFailureState();
						ResumeTimersAndSync();
						RefreshTrayIcon(debounced: true);
					});
				}
			}
			catch { }
			finally
			{
				_isApiRecovering = false;
			}
		}

		private void UpdateTimer_Tick(object? sender, System.EventArgs e)
		{
			// Reset to the standard user interval in case this tick was triggered by a temporary recovery timer
			_updateTimer.Interval = System.TimeSpan.FromMinutes(AppConfig.Current.RefreshInterval > 0 ? AppConfig.Current.RefreshInterval : 15);

#if !DEBUG
			_ = SyncWindowsLocationAsync();
			_ = RefreshAllLocationsCacheAsync();
#endif
		}

		private void NetworkChange_NetworkAvailabilityChanged(object? sender, System.Net.NetworkInformation.NetworkAvailabilityEventArgs e)
		{
			EvaluateNetworkStatus();
		}

		private void NetworkChange_NetworkAddressChanged(object? sender, System.EventArgs e)
		{
			EvaluateNetworkStatus();
		}

		private async void EvaluateNetworkStatus()
		{
			try
			{
				bool connected = await IsNetworkConnectedAsync();

				Application.Current.Dispatcher.Invoke(() =>
				{
					if (connected)
					{
						if (_isOffline)
						{
							_isOffline = false;
							ResumeTimersAndSync();
							RefreshTrayIcon(debounced: true);
						}
					}
					else
					{
						if (_connectionFailureType == NetworkFailureType.FirewallOrAntivirusBlocked && HasActiveNetworkInterface())
						{
							return;
						}

						if (!_isOffline)
						{
							_isOffline = true;
							_connectionFailureType = NetworkFailureType.Offline;
							_slideoutInstance?.ViewModel.ConnectionFailureType = NetworkFailureType.Offline;
							SavedLocation? homeLoc;
							lock (AppConfig.Current.ConfigLock)
							{
								homeLoc = AppConfig.Current.SavedLocations.Find(l => l.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) && l.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase));
							}
							if (homeLoc != null && AppConfig.Current.WeatherCache.ContainsKey(homeLoc.DisplayName))
							{
								if (!_recoveryTimer.IsEnabled) _recoveryTimer.Start();
								RefreshTrayIcon(debounced: true);
							}
							else
							{
								UpdateTrayIcon("Off");
								try { TrayIcon.ToolTipText = "Waiting for connection..."; } catch { }
							}
						}
					}
				});
			}
			catch
			{
				// Suppress transient COM exceptions during system wake/unlock from H.NotifyIcon
			}
		}

		public void ApplyHotkeyRegistration()
		{
			if (_windowHandle == System.IntPtr.Zero) return;

			NativeMethods.UnregisterHotKey(_windowHandle, HOTKEY_ID);

			if (AppConfig.Current.EnableHotkey)
			{
				NativeMethods.RegisterHotKey(_windowHandle, HOTKEY_ID, AppConfig.Current.HotkeyModifiers, AppConfig.Current.HotkeyKey);
			}
		}

		public void SuspendGlobalHotkeys()
		{
			if (_windowHandle != System.IntPtr.Zero)
			{
				NativeMethods.UnregisterHotKey(_windowHandle, HOTKEY_ID);
			}
		}

		public void ResumeGlobalHotkeys()
		{
			ApplyHotkeyRegistration();
		}

		protected override void OnSourceInitialized(System.EventArgs e)
		{
			base.OnSourceInitialized(e);
			var helper = new System.Windows.Interop.WindowInteropHelper(this);
			System.IntPtr hwnd = helper.Handle;
			_windowHandle = hwnd;

			int extendedStyle = NativeMethods.GetWindowLong(hwnd, GWL_EXSTYLE);
			int result = NativeMethods.SetWindowLong(hwnd, GWL_EXSTYLE, extendedStyle | WS_EX_TOOLWINDOW);
			if (result == 0)
			{
				Debug.WriteLine("SetWindowLong failed.");
			}

			_taskbarCreatedMessageId = NativeMethods.RegisterWindowMessage("TaskbarCreated");
			_source = System.Windows.Interop.HwndSource.FromHwnd(_windowHandle);
			_source?.AddHook(HwndHook);
			ApplyHotkeyRegistration();

			// Eager Initialization: Safely build Settings in the background AFTER MainWindow is fully loaded.
			// This breaks the circular dependency loop and prevents the boot crash!
			Application.Current.Dispatcher.InvokeAsync(() =>
			{
				_settingsInstance ??= App.GetService<Settings>();

				InitializeTrayMenuPopup();

				if (_slideoutInstance != null && !_slideoutInstance.IsOpen)
				{
					_slideoutInstance.Opacity = 0;
					_slideoutInstance.Show();
					_slideoutInstance.UpdateLayout();

					var dummyRtb = new RenderTargetBitmap(1, 1, 96, 96, PixelFormats.Pbgra32);
					dummyRtb.Render(_slideoutInstance.ContentContainer);
					_slideoutInstance.Hide();
				}
			}, System.Windows.Threading.DispatcherPriority.Background);
		}

		private System.IntPtr HwndHook(System.IntPtr hwnd, int msg, System.IntPtr wParam, System.IntPtr lParam, ref bool handled)
		{
			if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
			{
				ToggleSlideout(fromHotkey: true);
				handled = true;
			}
			else if (msg == WM_ACTIVATE && wParam.ToInt32() == WA_INACTIVE)
			{
				if (_trayMenuInstance?.IsVisible == true && _trayMenuInstance?.Opacity > 0.1)
				{
					_trayMenuInstance.SoftHide();
				}
			}
			else if (msg == _taskbarCreatedMessageId)
			{
				System.Threading.Tasks.Task.Delay(500).ContinueWith(_ =>
				{
					Application.Current.Dispatcher.Invoke(() =>
					{
						TrayIcon.Visibility = Visibility.Collapsed;
						TrayIcon.Visibility = Visibility.Visible;
						RefreshTrayIcon(debounced: true);
					});
				});
			}
			return System.IntPtr.Zero;
		}

		protected override void OnClosed(EventArgs e)
		{
			System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged -= NetworkChange_NetworkAvailabilityChanged;
			System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= NetworkChange_NetworkAddressChanged;
			Microsoft.Win32.SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
			Microsoft.Win32.SystemEvents.SessionSwitch -= SystemEvents_SessionSwitch;
			_source?.RemoveHook(HwndHook);
			NativeMethods.UnregisterHotKey(_windowHandle, HOTKEY_ID);
			_currentTrayIcon?.Dispose();
			TrayIcon?.Dispose();
			base.OnClosed(e);
		}

		public void UpdateSlideoutIconState()
		{
			_slideoutInstance?.ViewModel.UseAnimatedIcons = AppConfig.Current.UseAnimatedIcons;
		}

		public void UpdateSlideoutAlertsVisibility()
		{
			lock (AppConfig.Current.ConfigLock)
			{
				foreach (var loc in AppConfig.Current.SavedLocations) loc.UpdateAlertToggleOpacity();
			}
			if (_slideoutInstance is not null)
			{
				_slideoutInstance.ViewModel.AlertState.GlobalAlertsVisibility = AppConfig.Current.EnableWeatherAlerts ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
				_slideoutInstance.ViewModel.AlertState.GlobalAlertToneVisibility = (AppConfig.Current.EnableWeatherAlerts && AppConfig.Current.EnableAlertTone) ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
				_slideoutInstance.RefreshSavedLocations();
			}
		}

		public void UpdateSlideoutDefaultView()
		{
			_slideoutInstance?.ApplyDefaultView(AppConfig.Current.DefaultView);
		}

		public void SetSlideoutScale(double scale)
		{
			AppConfig.Current.SlideoutScale = scale;
			if (_slideoutInstance is SecondaryViews secondaryViews)
			{
				secondaryViews.ViewModel.UI_Scale = scale;
			}
		}

		public static void ApplyGlobalTheme()
		{
			if (AppConfig.Current.ThemePreference == "Light")
				Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Light);
			else if (AppConfig.Current.ThemePreference == "Dark")
				Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Dark);
			else
			{
				var sysTheme = Wpf.Ui.Appearance.ApplicationThemeManager.GetSystemTheme();
				var targetTheme = sysTheme == Wpf.Ui.Appearance.SystemTheme.Light ? Wpf.Ui.Appearance.ApplicationTheme.Light : Wpf.Ui.Appearance.ApplicationTheme.Dark;
				Wpf.Ui.Appearance.ApplicationThemeManager.Apply(targetTheme);
			}
		}

		public void RefreshThemeAcrossApp()
		{
			ApplyGlobalTheme();
			_slideoutInstance?.RefreshTheme();

			if (_trayMenuInstance != null)
			{
				_trayMenuInstance.Close();
				_trayMenuInstance = null;

				Application.Current.Dispatcher.InvokeAsync(() =>
				{
					InitializeTrayMenuPopup();
				}, System.Windows.Threading.DispatcherPriority.Background);
			}
		}

		private DateTime _lastToggleTime = DateTime.MinValue;

		private async void ToggleSlideout(bool fromHotkey = false)
		{
			if (_slideoutInstance == null) return;

			if (Math.Abs((DateTime.Now - _lastToggleTime).TotalMilliseconds) < 300) return;
			_lastToggleTime = DateTime.Now;

			if (_trayMenuInstance?.IsVisible == true && _trayMenuInstance?.Opacity > 0.1)
			{
				_trayMenuInstance.SoftHide(force: true);
				await System.Threading.Tasks.Task.Delay(120); // Exact duration of SoftHide to cleanly hand off the UI thread
			}

			if (!_slideoutInstance.IsOpen && Math.Abs((DateTime.Now - _slideoutInstance.LastClosed).TotalMilliseconds) < 250)
			{
				// The taskbar steals focus when clicked, triggering Deactivated (which hides the window) 
				// milliseconds BEFORE this MouseUp event fires. If it was just hidden, abort the re-open.
				return;
			}

			// All rendering, data-binding, and JSON compiling was already handled silently in the background
			if (_slideoutInstance.IsOpen)
			{
				_slideoutInstance.SlideOut();
			}
			else
			{
				_slideoutInstance.SlideIn(fromHotkey);
			}
		}

		private TrayMenu? _trayMenuInstance;
		private Settings? _settingsInstance;
		private DateTime _lastPopupCloseTime = DateTime.MinValue;

		private void InitializeTrayMenuPopup()
		{
			if (_trayMenuInstance != null) return;

			_trayMenuInstance = new TrayMenu { Opacity = 0, ShowActivated = false };
			_trayMenuInstance.Show();

			_trayMenuInstance.RequestClose += (_, _) =>
			{
				_lastPopupCloseTime = DateTime.Now;
				if (System.Windows.Input.Mouse.Captured == _trayMenuInstance)
				{
					System.Windows.Input.Mouse.Capture(null);
				}
			};
		}

		private async void TrayIcon_TrayRightMouseUp(object _, RoutedEventArgs _1)
		{
			if (System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Enter) ||
				System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Space))
			{
				ToggleSlideout(fromHotkey: false);
				return;
			}

			if (_trayMenuInstance == null)
			{
				InitializeTrayMenuPopup();
			}
			else if (_trayMenuInstance.IsVisible && _trayMenuInstance?.Opacity > 0.1)
			{
				_trayMenuInstance.SoftHide();
				return;
			}
			else if (Math.Abs((DateTime.Now - _lastPopupCloseTime).TotalMilliseconds) < 100 ||
				(_trayMenuInstance?.LastClosed != null && Math.Abs((DateTime.Now - _trayMenuInstance.LastClosed).TotalMilliseconds) < 100))
			{
				return;
			}

			if (Math.Abs((DateTime.Now - _lastToggleTime).TotalMilliseconds) < 350)
			{
				return;
			}

			if (_slideoutInstance != null)
			{
				double msSinceClosed = (DateTime.Now - _slideoutInstance.LastClosed).TotalMilliseconds;

				// 200ms slide + 30ms visual buffer + 20ms for the OS to process this.Hide()
				if (_slideoutInstance.IsOpen || msSinceClosed < 250)
				{
					if (_slideoutInstance.IsOpen)
					{
						_slideoutInstance.SlideOut();
						await System.Threading.Tasks.Task.Delay(250);
					}
					else
					{
						int remainingDelay = (int)(250 - msSinceClosed);
						if (remainingDelay > 0)
						{
							await System.Threading.Tasks.Task.Delay(remainingDelay);
						}
					}
				}
			}

			NativeMethods.SetForegroundWindow(_windowHandle);

			// Prevent layout skips
			_trayMenuInstance?.UpdateLayout();
			_trayMenuInstance?.ShowMenu();
		}

		public static async System.Threading.Tasks.Task SyncWindowsLocationAsync()
		{
			if (!AppConfig.Current.UseWindowsLocation)
			{
				bool changed = false;

				lock (AppConfig.Current.ConfigLock)
				{
					for (int i = AppConfig.Current.SavedLocations.Count - 1; i >= 0; i--)
					{
						var loc = AppConfig.Current.SavedLocations[i];

						if (loc.IsWindowsLocation)
						{
							loc.IsWindowsLocation = false;
							changed = true;
						}

						if (loc.AddedByGps)
						{
							bool isHome = loc.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) && loc.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase);

							if (isHome)
							{
								loc.AddedByGps = false; // Preserve the location, but strip its GPS origin identity
								changed = true;
							}
							else
							{
								AppConfig.Current.SavedLocations.RemoveAt(i);
								changed = true;
							}
						}
					}
				}

				if (changed)
				{
					Application.Current.Dispatcher.Invoke(() => System.Windows.Application.Current.Windows.OfType<SecondaryViews>().FirstOrDefault()?.RefreshSavedLocations());
				}
				return;
			}

			try
			{
				var accessStatus = await Windows.Devices.Geolocation.Geolocator.RequestAccessAsync();
				if (accessStatus != Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed) return;

				var locator = new Windows.Devices.Geolocation.Geolocator();

				using var cts = new System.Threading.CancellationTokenSource();
				var geoTask = locator.GetGeopositionAsync(System.TimeSpan.FromMinutes(5), System.TimeSpan.FromSeconds(10)).AsTask(cts.Token);
				var timeoutTask = System.Threading.Tasks.Task.Delay(10000, cts.Token);

				var completedTask = await System.Threading.Tasks.Task.WhenAny(geoTask, timeoutTask);
				if (completedTask == timeoutTask)
				{
					cts.Cancel();
					return;
				}

				cts.Cancel();
				var position = await geoTask;

				string lat = position.Coordinate.Point.Position.Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
				string lon = position.Coordinate.Point.Position.Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture);

				var geoResult = await WeatherService.GetReverseGeocodeAsync(lat, lon);
				if (geoResult.HasValue && !string.IsNullOrWhiteSpace(geoResult.Value.City))
				{
					string locCity = geoResult.Value.City;
					string locState = geoResult.Value.State;
					string locCountry = geoResult.Value.Country;

					bool listChanged = false;

					lock (AppConfig.Current.ConfigLock)
					{
						var oldGps = AppConfig.Current.SavedLocations.Find(l => l.AddedByGps);
						if (oldGps != null && (!oldGps.City.Equals(locCity, System.StringComparison.OrdinalIgnoreCase) || (!string.IsNullOrEmpty(oldGps.State) && !string.IsNullOrEmpty(locState) && !oldGps.State.Equals(locState, System.StringComparison.OrdinalIgnoreCase))))
						{
							bool oldGpsWasHome = oldGps.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) &&
												 oldGps.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase);
							AppConfig.Current.SavedLocations.Remove(oldGps);
							if (oldGpsWasHome)
							{
								AppConfig.Current.City = locCity;
								AppConfig.Current.State = locState;
								AppConfig.Current.Country = locCountry;
							}
							listChanged = true;
						}

						foreach (var loc in AppConfig.Current.SavedLocations)
						{
							if (loc.IsWindowsLocation)
							{
								loc.IsWindowsLocation = false;
								listChanged = true;
							}
						}

						var match = AppConfig.Current.SavedLocations.Find(l =>
							l.City.Equals(locCity, System.StringComparison.OrdinalIgnoreCase) &&
							(string.IsNullOrEmpty(l.State) || string.IsNullOrEmpty(locState) || l.State.Equals(locState, System.StringComparison.OrdinalIgnoreCase)));

						if (match != null)
						{
							if (!match.IsWindowsLocation)
							{
								match.IsWindowsLocation = true;
								listChanged = true;
							}
						}
						else
						{
							AppConfig.Current.SavedLocations.Add(new SavedLocation { City = locCity, State = locState, Country = locCountry, IsWindowsLocation = true, AddedByGps = true });
							listChanged = true;
						}
					}

					if (listChanged)
					{
						SettingsManager.Save();
						Application.Current.Dispatcher.Invoke(() => System.Windows.Application.Current.Windows.OfType<SecondaryViews>().FirstOrDefault()?.RefreshSavedLocations());
					}
				}
			}
			catch (System.UnauthorizedAccessException)
			{
			}
			catch (System.Runtime.InteropServices.COMException)
			{
			}
			catch (System.Exception ex)
			{
				App.LogCrash(ex, "SyncWindowsLocationAsync Failure");
			}
		}

		public async System.Threading.Tasks.Task<CachedWeatherData?> FetchWeatherByLocation(string city, string state, string country, bool isTemporary = false, bool isManualSwap = false)
		{
			if (!System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable())
			{
				Application.Current.Dispatcher.Invoke(() =>
				{
					_isOffline = true;
					_connectionFailureType = NetworkFailureType.Offline;
					_slideoutInstance?.ViewModel.ConnectionFailureType = NetworkFailureType.Offline;
					if (city.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) && state.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase))
					{
						UpdateTrayIcon("Off");
						try { TrayIcon.ToolTipText = "Waiting for connection..."; } catch { }
					}
				});
				return null;
			}

			try
			{
				var coords = await WeatherService.GetCoordinatesAsync(city, state, country);
				if (coords == null)
				{
					_ = HandleFetchFailureAsync(city, state);
					return null;
				}

				return await FetchAndUpdateTemperature(coords.Value.Latitude.ToString(), coords.Value.Longitude.ToString(), city, state, country, isTemporary, isManualSwap);
			}
			catch (System.Exception ex)
			{
				App.LogCrash(ex, "FetchWeatherByLocation API Failure");
				_ = HandleFetchFailureAsync(city, state, ex);
				return null;
			}
		}

		public async System.Threading.Tasks.Task<CachedWeatherData?> FetchAndUpdateTemperature(string latitude, string longitude, string displayCity, string state, string country, bool isTemporary = false, bool _1 = false)
		{
			_ = double.TryParse(latitude, out double latValInit);
			_ = double.TryParse(longitude, out double lonValInit);

			try
			{
				var bulkData = await WeatherService.GetWeatherBulkAsync([latValInit], [lonValInit], [displayCity], AppConfig.Current.UseCelsius, AppConfig.Current.Use24HourClock, AppConfig.Current.FlipWindArrow, AppConfig.Current.UseKph, AppConfig.Current.UseCm);
				var data = bulkData.FirstOrDefault();
				if (data == null)
				{
					App.LogDiagnostic("FetchAndUpdateTemperature", $"Bulk weather result missing or null for '{displayCity}, {state}'.");
					_ = HandleFetchFailureAsync(displayCity, state);
					return null;
				}

				SavedLocation? activeLoc;
				lock (AppConfig.Current.ConfigLock)
				{
					activeLoc = AppConfig.Current.SavedLocations.Find(l => l.City.Equals(displayCity, System.StringComparison.OrdinalIgnoreCase) && l.State.Equals(state, System.StringComparison.OrdinalIgnoreCase) && l.Country.Equals(country, System.StringComparison.OrdinalIgnoreCase));
				}
				int alertFilterLevel = activeLoc?.AlertFilterLevel ?? 1;

				if (AppConfig.Current.EnableWeatherAlerts && alertFilterLevel > 0)
				{
					System.Collections.Generic.HashSet<string> dismissedAlertsCopy;
					lock (AppConfig.Current.ConfigLock)
					{
						dismissedAlertsCopy = [.. AppConfig.Current.DismissedAlerts];
					}
					data.AlertsData = await AlertService.GetAlertsAsync(latValInit, lonValInit, displayCity, country, dismissedAlertsCopy, alertFilterLevel);
				}

				string locKeyForCache = activeLoc?.DisplayName ?? displayCity;
				lock (AppConfig.Current.ConfigLock)
				{
					AppConfig.Current.WeatherCache[locKeyForCache] = data;
				}

				if (activeLoc != null)
				{
					Application.Current.Dispatcher.Invoke(() =>
					{
						lock (AppConfig.Current.ConfigLock)
						{
							var activeAlerts = (AppConfig.Current.EnableWeatherAlerts && activeLoc.AlertFilterLevel > 0)
								? data.AlertsData.FindAll(a => a.SeverityLevel >= activeLoc.AlertFilterLevel)
								: [];
							if (activeAlerts.Count > 0)
							{
								activeLoc.HasActiveAlert = true;
								var brush = new SolidColorBrush(Color.FromRgb(220, 53, 69));
								brush.Freeze();
								activeLoc.AlertIconColor = brush;
								activeLoc.ActiveAlertIds.Clear();
								foreach (var a in activeAlerts) activeLoc.ActiveAlertIds.Add(a.Id);
							}
							else
							{
								activeLoc.HasActiveAlert = false;
								activeLoc.ActiveAlertIds.Clear();
							}

							_slideoutInstance?.ViewModel.AlertState.RebuildGlobalAlerts(AppConfig.Current.SavedLocations, AppConfig.Current.WeatherCache);
						}
					});
				}

				bool hasNewAlert = false;
				System.Collections.Generic.List<string> newAlertScopedIds = [];
				bool allNewAlertsHaveExpiry = true;
				DateTimeOffset? maxNewAlertExpiresUtc = null;
				bool canPlayForLocation = !isTemporary || activeLoc != null;
				if (canPlayForLocation)
				{
					string locKey = activeLoc?.DisplayName ?? displayCity;
					lock (AppConfig.Current.ConfigLock)
					{
						foreach (var alert in data.AlertsData)
						{
							if (alert.IsExpired) continue;
							string playedKey = $"{locKey}_{alert.Id}";
							if (AppConfig.Current.PlayedAlerts.Add(playedKey))
							{
								hasNewAlert = true;
								newAlertScopedIds.Add(playedKey);
								if (alert.ExpiresUtc.HasValue)
								{
									if (!maxNewAlertExpiresUtc.HasValue || alert.ExpiresUtc.Value > maxNewAlertExpiresUtc.Value)
									{
										maxNewAlertExpiresUtc = alert.ExpiresUtc.Value;
									}
								}
								else
								{
									allNewAlertsHaveExpiry = false;
								}
							}
						}
					}

					if (hasNewAlert) SettingsManager.Save();
				}

				if (hasNewAlert && AppConfig.Current.EnableAlertTone && activeLoc != null && activeLoc.AlertFilterLevel > 0 && activeLoc.PlayAlertTone)
				{
					_ = AudioService.PlayAlertToneAsync(AppConfig.Current.SelectedAlertTone, AppConfig.Current.AlertVolume, 1);
				}

				if (hasNewAlert && AppConfig.Current.EnableWeatherAlerts && AppConfig.Current.EnableSystemAlertNotifications && activeLoc != null && activeLoc.AlertFilterLevel > 0)
				{
					ShowAlertNotification([activeLoc.DisplayName], newAlertScopedIds, allNewAlertsHaveExpiry ? maxNewAlertExpiresUtc : null);
				}

				Application.Current.Dispatcher.Invoke(() =>
				{
					ClearConnectionFailureState();
					_updateTimer.Interval = System.TimeSpan.FromMinutes(AppConfig.Current.RefreshInterval > 0 ? AppConfig.Current.RefreshInterval : 15);
				});
				return data;
			}
			catch (System.Exception ex)
			{
				App.LogCrash(ex, "FetchAndUpdateTemperature API Failure");
				_ = HandleFetchFailureAsync(displayCity, state, ex);
				_slideoutInstance?.ShowLoadingState();
				return null;
			}
		}

		private static System.Drawing.Icon? CreateAppIcon(int iconWidth, int iconHeight)
		{
			System.Drawing.Bitmap? sourceBitmap = null;
			try
			{
				var resourceInfo = Application.GetResourceStream(new Uri("pack://application:,,,/IconLogo.ico"));
				if (resourceInfo != null)
				{
					using var stream = resourceInfo.Stream;
					using var rawIcon = new System.Drawing.Icon(stream, 256, 256);
					sourceBitmap = rawIcon.ToBitmap();
				}
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "CreateAppIcon Resource Load Failure");
			}

			if (sourceBitmap == null)
			{
				try
				{
					if (!string.IsNullOrEmpty(Environment.ProcessPath))
					{
						using var assocIcon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath);
						sourceBitmap = assocIcon?.ToBitmap();
					}
				}
				catch { }
			}

			if (sourceBitmap == null) return null;

			try
			{
				using (sourceBitmap)
				using (var resized = new System.Drawing.Bitmap(iconWidth, iconHeight, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
				{
					using (var g = System.Drawing.Graphics.FromImage(resized))
					{
						g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
						g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
						g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
						g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
						g.Clear(System.Drawing.Color.Transparent);
						g.DrawImage(sourceBitmap, 0, 0, iconWidth, iconHeight);
					}

					using var pngStream = new System.IO.MemoryStream();
					resized.Save(pngStream, System.Drawing.Imaging.ImageFormat.Png);
					byte[] pngBytes = pngStream.ToArray();

					using var icoStream = new System.IO.MemoryStream();
					using (var writer = new System.IO.BinaryWriter(icoStream, System.Text.Encoding.UTF8, leaveOpen: true))
					{
						writer.Write((short)0);
						writer.Write((short)1);
						writer.Write((short)1);
						writer.Write((byte)(iconWidth >= 256 ? 0 : iconWidth));
						writer.Write((byte)(iconHeight >= 256 ? 0 : iconHeight));
						writer.Write((byte)0);
						writer.Write((byte)0);
						writer.Write((short)1);
						writer.Write((short)32);
						writer.Write(pngBytes.Length);
						writer.Write(22);
						writer.Write(pngBytes);
					}

					icoStream.Position = 0;
					return new System.Drawing.Icon(icoStream);
				}
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "CreateAppIcon Resize Failure");
				return null;
			}
		}

		private void UpdateTrayIconToAppLogo()
		{
			try
			{
				System.Drawing.Icon? newIcon = CreateAppIcon(128, 128);
				if (newIcon != null)
				{
					TrayIcon.Icon = newIcon;
					_currentTrayIcon?.Dispose();
					_currentTrayIcon = newIcon;
					return;
				}
			}
			catch { }

			UpdateTrayIcon("--°", null);
		}

		public void ShowAlertNotification(System.Collections.Generic.IReadOnlyList<string> locationNames, System.Collections.Generic.IEnumerable<string> newAlertScopedIds, DateTimeOffset? expirationTimeUtc = null)
		{
			if (!AppConfig.Current.EnableWeatherAlerts || !AppConfig.Current.EnableSystemAlertNotifications || locationNames.Count == 0)
				return;

			string? singleLocation = locationNames.Count == 1 ? locationNames[0] : null;
			string message = singleLocation != null
				? $"{singleLocation} is under an active weather alert. Click here to peek the details."
				: "New alerts for multiple locations. Click here to peek the details.";

			_notifiedAlertScopedIds.Clear();
			foreach (string scopedId in newAlertScopedIds)
			{
				if (!string.IsNullOrWhiteSpace(scopedId)) _notifiedAlertScopedIds.Add(scopedId);
			}

			_hasActiveAlertNotification = true;

			AlertToastService.ShowAlertToast("Important Weather Information!", message, singleLocation, expirationTimeUtc);
		}

		public static void ShowUpdateNotification(string title, string message, string? version = null)
		{
			if (AlertToastService.IsPackaged || !AppConfig.Current.EnableSystemAlertNotifications) return;

			AlertToastService.ShowUpdateToast(title, message, version ?? LatestUpdateVersion);
		}

		public static void OpenUpdateReleasePage(string? version = null)
		{
			if (AlertToastService.IsPackaged) return;

			string targetVersion = !string.IsNullOrWhiteSpace(version) ? version : LatestUpdateVersion;
			try
			{
				string url = string.IsNullOrWhiteSpace(targetVersion)
					? "https://github.com/crustyoldhuman/SkyPeek/releases"
					: $"https://github.com/crustyoldhuman/SkyPeek/releases/tag/{targetVersion}";

				Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "OpenUpdateReleasePage Failure");
			}

			AlertToastService.ClearUpdateToast();
		}

		public void DismissUpdateNotification(string? version = null)
		{
			if (AlertToastService.IsPackaged) return;

			string targetVersion = !string.IsNullOrWhiteSpace(version) ? version : LatestUpdateVersion;
			IsUpdateAvailable = false;

			if (!string.IsNullOrWhiteSpace(targetVersion))
			{
				lock (AppConfig.Current.ConfigLock)
				{
					AppConfig.Current.LastDismissedUpdateVersion = targetVersion;
				}
				SettingsManager.Save();
			}

			AlertToastService.ClearUpdateToast();

			Application.Current.Dispatcher.Invoke(() =>
			{
				_trayMenuInstance?.UpdateButton.Visibility = Visibility.Collapsed;
			});
		}

		public void ClearAlertNotification()
		{
			_hasActiveAlertNotification = false;
			_notifiedAlertScopedIds.Clear();
			AlertToastService.ClearAlertToast();
		}

		private void ReconcileAlertNotificationState()
		{
			if (!_hasActiveAlertNotification) return;

			if (!AppConfig.Current.EnableWeatherAlerts || !AppConfig.Current.EnableSystemAlertNotifications)
			{
				ClearAlertNotification();
				return;
			}

			var activeAlerts = _slideoutInstance?.ViewModel.AlertState.CurrentAlerts;
			if (activeAlerts == null || activeAlerts.Count == 0)
			{
				ClearAlertNotification();
				return;
			}

			if (_notifiedAlertScopedIds.Count > 0 && !activeAlerts.Any(a => !a.IsExpired && _notifiedAlertScopedIds.Contains(a.ScopedId)))
			{
				ClearAlertNotification();
			}
		}

		public void DismissAlertsByIds(System.Collections.Generic.IEnumerable<string> alertIds)
		{
			var idSet = new System.Collections.Generic.HashSet<string>(alertIds.Where(id => !string.IsNullOrWhiteSpace(id)));
			if (idSet.Count == 0) return;

			lock (AppConfig.Current.ConfigLock)
			{
				foreach (string alertId in idSet)
				{
					AppConfig.Current.DismissedAlerts.Add(alertId);
				}

				CurrentWeather?.AlertsData?.RemoveAll(a => idSet.Contains(a.Id));
				_slideoutInstance?.ViewModel.CurrentWeather?.AlertsData?.RemoveAll(a => idSet.Contains(a.Id));
				foreach (var cached in AppConfig.Current.WeatherCache.Values)
				{
					cached.AlertsData?.RemoveAll(a => idSet.Contains(a.Id));
				}

				foreach (var loc in AppConfig.Current.SavedLocations)
				{
					foreach (string alertId in idSet)
					{
						if (loc.ActiveAlertIds.Remove(alertId))
						{
							AppConfig.Current.SeenBackgroundAlertIds.Add($"{loc.DisplayName}_{alertId}");
						}
					}
					if (loc.ActiveAlertIds.Count == 0)
					{
						loc.HasActiveAlert = false;
					}
				}
			}

			SettingsManager.Save();

			Application.Current.Dispatcher.Invoke(() =>
			{
				lock (AppConfig.Current.ConfigLock)
				{
					_slideoutInstance?.ViewModel.AlertState.RebuildGlobalAlerts(AppConfig.Current.SavedLocations, AppConfig.Current.WeatherCache);
				}
				_slideoutInstance?.RefreshSavedLocations();
			});

			RefreshTrayIcon(debounced: true);
		}

		private void HandleAlertToastActivated(AlertToastService.ToastActivationAction action, string? target)
		{
			Application.Current.Dispatcher.InvokeAsync(async () =>
			{
				if (action == AlertToastService.ToastActivationAction.OpenUpdate)
				{
					OpenUpdateReleasePage(target);
					return;
				}

				if (action != AlertToastService.ToastActivationAction.ViewAlerts)
				{
					return;
				}

				ClearAlertNotification();

				if (_trayMenuInstance?.IsVisible == true && _trayMenuInstance?.Opacity > 0.1)
				{
					_trayMenuInstance.SoftHide(force: true);
					await System.Threading.Tasks.Task.Delay(120);
				}

				if (_slideoutInstance != null && Math.Abs((DateTime.Now - _slideoutInstance.LastClosed).TotalMilliseconds) < 280)
				{
					await System.Threading.Tasks.Task.Delay(280);
				}

				if (_slideoutInstance != null && _slideoutInstance.ViewModel.AlertState.CurrentAlerts.Count > 0)
				{
					OpenSlideoutToAlerts(target, forceOpen: true);
				}
			});
		}

		public void OpenSlideoutToAlerts(string? targetLocation = null, bool forceOpen = false)
		{
			if (_slideoutInstance == null) return;

			_slideoutInstance.TabCurrent.Tag = "Unselected";
			_slideoutInstance.TabHourly.Tag = "Unselected";
			_slideoutInstance.Tab10Day.Tag = "Unselected";
			_slideoutInstance.ViewModel.CurrentActiveView = "Alerts";

			if (!_slideoutInstance.IsOpen)
			{
				if (forceOpen || Math.Abs((DateTime.Now - _slideoutInstance.LastClosed).TotalMilliseconds) >= 250)
				{
					_lastToggleTime = DateTime.Now;
					_slideoutInstance.SlideIn(false);
				}
			}
			else
			{
				_slideoutInstance.Activate();
				var hwnd = new System.Windows.Interop.WindowInteropHelper(_slideoutInstance).Handle;
				if (hwnd != IntPtr.Zero) NativeMethods.SetForegroundWindow(hwnd);
			}

			if (!string.IsNullOrEmpty(targetLocation))
			{
				_slideoutInstance.ScrollToAlertLocation(targetLocation);
			}
		}

		public void ClearAllAlerts()
		{
			lock (AppConfig.Current.ConfigLock)
			{
				if (CurrentWeather?.AlertsData != null)
				{
					foreach (var alert in CurrentWeather.AlertsData)
					{
						AppConfig.Current.DismissedAlerts.Add(alert.Id);
					}
					CurrentWeather.AlertsData.Clear();
				}

				foreach (var cached in AppConfig.Current.WeatherCache.Values)
				{
					if (cached.AlertsData != null)
					{
						foreach (var alert in cached.AlertsData)
						{
							AppConfig.Current.DismissedAlerts.Add(alert.Id);
						}
						cached.AlertsData.Clear();
					}
				}

				foreach (var loc in AppConfig.Current.SavedLocations)
				{
					foreach (var id in loc.ActiveAlertIds)
					{
						AppConfig.Current.DismissedAlerts.Add(id);
					}
					loc.HasActiveAlert = false;
					loc.ActiveAlertIds.Clear();
				}
			}

			SettingsManager.Save();
			ClearAlertNotification();
			RefreshTrayIcon(debounced: true);

			Application.Current.Dispatcher.Invoke(() =>
			{
				lock (AppConfig.Current.ConfigLock)
				{
					_slideoutInstance?.ViewModel.AlertState.RebuildGlobalAlerts(AppConfig.Current.SavedLocations, AppConfig.Current.WeatherCache);
				}
				_slideoutInstance?.RefreshSavedLocations();
			});
		}

		private System.Drawing.Icon? _currentTrayIcon;

		public System.Windows.Point GetTrayIconScreenPosition()
		{
			try
			{
				bool rectFound = false;

				var identifier = new NOTIFYICONIDENTIFIER
				{
					cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
					hWnd = TrayIcon.TrayIcon.WindowHandle,
					uID = 0,
					guidItem = TrayIcon.Id
				};

				if (NativeMethods.Shell_NotifyIconGetRect(ref identifier, out RECT rect) == 0)
				{
					rectFound = true;
				}
				else
				{
					for (uint i = 0; i <= 10; i++)
					{
						identifier.uID = i;

						identifier.guidItem = TrayIcon.Id;
						if (NativeMethods.Shell_NotifyIconGetRect(ref identifier, out rect) == 0)
						{
							rectFound = true;
							break;
						}

						identifier.guidItem = TrayIcon.TrayIcon.Id;
						if (NativeMethods.Shell_NotifyIconGetRect(ref identifier, out rect) == 0)
						{
							rectFound = true;
							break;
						}

						identifier.guidItem = Guid.Empty;
						if (NativeMethods.Shell_NotifyIconGetRect(ref identifier, out rect) == 0)
						{
							rectFound = true;
							break;
						}
					}
				}

				if (rectFound)
				{
					double scaleX = 1.0, scaleY = 1.0;
					IntPtr oldContext = NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
					try
					{
						POINT pt = new() { X = rect.Left, Y = rect.Top };
						IntPtr hMonitor = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
						if (NativeMethods.GetDpiForMonitor(hMonitor, NativeMethods.MDT_EFFECTIVE_DPI, out uint dpiX, out uint dpiY) == 0)
						{
							scaleX = dpiX / 96.0;
							scaleY = dpiY / 96.0;
						}
						else
						{
							var dpi = VisualTreeHelper.GetDpi(this);
							scaleX = dpi.DpiScaleX;
							scaleY = dpi.DpiScaleY;
						}
					}
					finally
					{
						if (oldContext != IntPtr.Zero)
						{
							NativeMethods.SetThreadDpiAwarenessContext(oldContext);
						}
					}

					double x = (rect.Left + (rect.Right - rect.Left) / 2.0) / scaleX;
					double y = (rect.Top + (rect.Bottom - rect.Top) / 2.0) / scaleY;
					return new System.Windows.Point(x, y);
				}
			}
			catch (System.Exception ex)
			{
				App.LogCrash(ex, "GetTrayIconScreenPosition Failure");
			}

			NativeMethods.GetCursorPosition(out POINT pos);
			var fallbackDpi = VisualTreeHelper.GetDpi(this);
			return new System.Windows.Point(pos.X / fallbackDpi.DpiScaleX, pos.Y / fallbackDpi.DpiScaleY);
		}

		public void RefreshTrayIcon(bool debounced = false)
		{
			if (!debounced)
			{
				_trayDebounceTimer.Stop();
				_trayDebounceTimer.Start();
				return;
			}

			if (_isBootLoading)
			{
				UpdateTrayIconToAppLogo();
				try { TrayIcon.ToolTipText = "Connecting to weather services..."; } catch { }
				return;
			}

			SavedLocation? homeLoc;
			lock (AppConfig.Current.ConfigLock)
			{
				homeLoc = AppConfig.Current.SavedLocations.Find(l => l.City.Equals(AppConfig.Current.City, System.StringComparison.OrdinalIgnoreCase) && l.State.Equals(AppConfig.Current.State, System.StringComparison.OrdinalIgnoreCase));
			}
			if (homeLoc != null && AppConfig.Current.WeatherCache.TryGetValue(homeLoc.DisplayName, out var data))
			{
				string trayTempText = data.Temp.Length >= 3 ? data.Temp : $"{data.Temp}°";
				Color? trayColor = null;
				int activeAlertCount = 0;
				if (AppConfig.Current.EnableWeatherAlerts && homeLoc.AlertFilterLevel > 0 && data.AlertsData != null && data.AlertsData.Count > 0)
				{
					var activeAlerts = data.AlertsData.FindAll(a => a.SeverityLevel >= homeLoc.AlertFilterLevel);
					activeAlertCount = activeAlerts.Count;
					if (activeAlerts.Count > 0)
					{
						var extremeAlert = System.Linq.Enumerable.First(System.Linq.Enumerable.OrderByDescending(activeAlerts, a => a.SeverityLevel));
						trayColor = extremeAlert.SeverityColor;
					}
				}
				UpdateTrayIcon(trayTempText, trayColor);

				string statusPrefix = _isOffline
					? "(Offline)\n"
					: (_connectionFailureType == NetworkFailureType.FirewallOrAntivirusBlocked
						? "(Connection Blocked)\n"
						: (_apiRecoveryTimer.IsEnabled ? "(API Unreachable)\n" : ""));
				string alertPrefix = activeAlertCount > 0 ? $"Active alerts: {activeAlertCount}\n" : "";
				string rawToolTip = $"{statusPrefix}{alertPrefix}{data.Status}\nHumidity: {data.Humidity}%\nWind: {data.WindSpeed} {data.WindSpeedUnit} {data.WindDir}";
				try { TrayIcon.ToolTipText = rawToolTip.Length <= 127 ? rawToolTip : rawToolTip[..124] + "..."; } catch { }
			}
			else
			{
#if !DEBUG
                _ = SyncWindowsLocationAsync();
				_ = RefreshAllLocationsCacheAsync(true);
#endif
			}
		}

		private void TrayIcon_TrayLeftMouseUp(object _, System.Windows.RoutedEventArgs _1)
		{
			ToggleSlideout(fromHotkey: false);
		}

		private void UpdateTrayIcon(string text, Color? alertColor = null)
		{
			if (text == "Off")
			{
				if (!_recoveryTimer.IsEnabled) _recoveryTimer.Start();
			}

			try
			{
				System.Drawing.Icon newIcon = TrayIconService.GenerateIcon(text, alertColor, VisualTreeHelper.GetDpi(this).PixelsPerDip, AppConfig.Current.EnableTrayAlertColors);
				TrayIcon.Icon = newIcon;

				_currentTrayIcon?.Dispose();
				_currentTrayIcon = newIcon;
			}
			catch { }
		}

		private static string GithubVersionPattern => @"""tag_name"":\s*""v?([^""]+)""";
		private static readonly System.Text.RegularExpressions.Regex _githubVersionRegex = new(GithubVersionPattern, System.Text.RegularExpressions.RegexOptions.Compiled);

		private static async System.Threading.Tasks.Task CheckForUpdatesAsync()
		{
			if (AlertToastService.IsPackaged) return;

			try
			{
				using var client = new System.Net.Http.HttpClient();
				client.DefaultRequestHeaders.Add("User-Agent", "SkyPeek");
				using var response = await client.GetAsync("https://api.github.com/repos/crustyoldhuman/SkyPeek/releases/latest");

				if (!response.IsSuccessStatusCode) return;

				string responseBody = await response.Content.ReadAsStringAsync();
				var match = _githubVersionRegex.Match(responseBody);
				if (match.Success)
				{
					if (Version.TryParse(match.Groups[1].Value, out Version? githubVersion))
					{
						var currentVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
						if (currentVersion != null && githubVersion > currentVersion)
						{
							if (AppConfig.Current.LastDismissedUpdateVersion != githubVersion.ToString())
							{
								LatestUpdateVersion = githubVersion.ToString();
								IsUpdateAvailable = true;

								if (AppConfig.Current.KnownUpdateVersion != LatestUpdateVersion)
								{
									AppConfig.Current.KnownUpdateVersion = LatestUpdateVersion;
									SettingsManager.Save();
								}

								ShowUpdateNotification("SkyPeek Update Available", $"Version {LatestUpdateVersion} is now available on GitHub.", LatestUpdateVersion);
							}
						}
					}
				}
			}
			catch (System.Exception ex)
			{
				App.LogCrash(ex, "CheckForUpdatesAsync API Failure");
			}
		}
	}
}