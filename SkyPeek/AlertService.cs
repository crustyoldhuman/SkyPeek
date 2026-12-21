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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Xml;

namespace SkyPeek
{
	[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.19041.0")]
	public static partial class AlertService
	{
		private static string UserAgent => App.UserAgent;
		private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string City, string State, string Country)> _reverseGeoCache = new();
		private static readonly System.Threading.SemaphoreSlim _nominatimThrottle = new(1, 1);
		private static DateTime _lastNominatimRequestUtc = DateTime.MinValue;

		private static readonly HttpClient _httpClient = new(new System.Net.Http.SocketsHttpHandler
		{
			PooledConnectionLifetime = System.TimeSpan.FromMinutes(5),
			PooledConnectionIdleTimeout = System.TimeSpan.FromMinutes(1),
			ConnectTimeout = System.TimeSpan.FromSeconds(10)
		})
		{
			Timeout = Timeout.InfiniteTimeSpan
		};

		private static bool IsTransientStatusCode(System.Net.HttpStatusCode statusCode) =>
			(int)statusCode >= 500 ||
			statusCode == System.Net.HttpStatusCode.RequestTimeout ||
			statusCode == System.Net.HttpStatusCode.TooManyRequests;

		private static async Task<HttpResponseMessage> SendWithRetryAsync(
			Func<HttpRequestMessage> requestFactory,
			int maxAttempts = 3,
			int attemptTimeoutSeconds = 20)
		{
			Exception? lastException = null;

			for (int attempt = 1; attempt <= maxAttempts; attempt++)
			{
				using HttpRequestMessage request = requestFactory();
				if (attempt > 1)
				{
					request.Headers.ConnectionClose = true;
				}

				using CancellationTokenSource attemptCts = new(TimeSpan.FromSeconds(attemptTimeoutSeconds));
				try
				{
					HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, attemptCts.Token);
					if (attempt < maxAttempts && IsTransientStatusCode(response.StatusCode))
					{
						response.Dispose();
						await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt * attempt));
						continue;
					}
					return response;
				}
				catch (Exception ex) when (attempt < maxAttempts && (ex is TaskCanceledException || ex is HttpRequestException || ex is IOException || ex is SocketException))
				{
					lastException = ex;
					await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt * attempt));
				}
				catch (TaskCanceledException ex) when (attemptCts.IsCancellationRequested)
				{
					throw new TimeoutException($"Alert request to '{request.RequestUri}' timed out after {attemptTimeoutSeconds}s on attempt {attempt}/{maxAttempts}.", ex);
				}
			}

			throw lastException ?? new TimeoutException($"Alert request failed after {maxAttempts} attempts.");
		}

		private static async Task<(string City, string State, string Country)?> GetReverseGeocodeAsync(string lat, string lon)
		{
			string cacheKey = double.TryParse(lat, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double dLat) &&
							  double.TryParse(lon, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double dLon)
				? $"{Math.Round(dLat, 3):F3},{Math.Round(dLon, 3):F3}"
				: $"{lat},{lon}";

			if (_reverseGeoCache.TryGetValue(cacheKey, out var cached)) return cached;

			await _nominatimThrottle.WaitAsync();
			try
			{
				if (_reverseGeoCache.TryGetValue(cacheKey, out cached)) return cached;

				double elapsedMs = (DateTime.UtcNow - _lastNominatimRequestUtc).TotalMilliseconds;
				if (elapsedMs < 1100)
				{
					await Task.Delay((int)(1100 - elapsedMs));
				}
				_lastNominatimRequestUtc = DateTime.UtcNow;

				string geoUrl = $"https://nominatim.openstreetmap.org/reverse?format=json&lat={lat}&lon={lon}&zoom=10&addressdetails=1";
				using HttpResponseMessage geoResponse = await SendWithRetryAsync(() =>
				{
					HttpRequestMessage req = new(HttpMethod.Get, geoUrl);
					req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
					return req;
				}, maxAttempts: 2, attemptTimeoutSeconds: 15);
				if (!geoResponse.IsSuccessStatusCode) return null;

				string geoJson = await geoResponse.Content.ReadAsStringAsync();
				using JsonDocument geoDoc = JsonDocument.Parse(geoJson);

				if (!geoDoc.RootElement.TryGetProperty("address", out var address)) return null;

				string city = address.TryGetProperty("city", out var cProp) ? cProp.GetString() ?? "" : "";
				if (string.IsNullOrWhiteSpace(city)) city = address.TryGetProperty("town", out var tProp) ? tProp.GetString() ?? "" : "";
				if (string.IsNullOrWhiteSpace(city)) city = address.TryGetProperty("village", out var vProp) ? vProp.GetString() ?? "" : "";

				string state = address.TryGetProperty("state", out var sProp) ? sProp.GetString() ?? "" : "";
				string countryCode = address.TryGetProperty("country_code", out var ccProp) ? ccProp.GetString() ?? "" : "";

				if (countryCode.Equals("gb", StringComparison.OrdinalIgnoreCase) ||
					countryCode.Equals("uk", StringComparison.OrdinalIgnoreCase) ||
					countryCode.Equals("au", StringComparison.OrdinalIgnoreCase))
				{
					List<string> subRegions = [];
					if (!string.IsNullOrWhiteSpace(state)) subRegions.Add(state);
					foreach (var prop in address.EnumerateObject())
					{
						if (prop.Value.ValueKind == JsonValueKind.String)
						{
							string val = prop.Value.GetString() ?? "";
							string nameLower = prop.Name.ToLowerInvariant();
							if (!string.IsNullOrWhiteSpace(val) && val.Length > 2 &&
								!val.Equals("England", StringComparison.OrdinalIgnoreCase) &&
								!val.Equals("Scotland", StringComparison.OrdinalIgnoreCase) &&
								!val.Equals("Wales", StringComparison.OrdinalIgnoreCase) &&
								!val.Equals("Northern Ireland", StringComparison.OrdinalIgnoreCase) &&
								!val.Equals("United Kingdom", StringComparison.OrdinalIgnoreCase) &&
								!val.Equals("Australia", StringComparison.OrdinalIgnoreCase) &&
								nameLower != "country" && nameLower != "country_code" && nameLower != "postcode" && !nameLower.StartsWith("iso3166"))
							{
								subRegions.Add(val);
							}
						}
					}
					if (subRegions.Count > 0) state = string.Join("|", subRegions.Distinct(StringComparer.OrdinalIgnoreCase));
				}

				string country = countryCode.ToUpperInvariant() switch
				{
					"US" => "USA",
					"GB" => "UK",
					"AU" => "Australia",
					"CA" => "Canada",
					"NZ" => "New Zealand",
					_ => address.TryGetProperty("country", out var cnProp) ? cnProp.GetString() ?? "" : ""
				};

				if (string.IsNullOrWhiteSpace(city) && string.IsNullOrWhiteSpace(state)) return null;

				var result = (city, state, country);
				_reverseGeoCache[cacheKey] = result;
				return result;
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "AlertService.GetReverseGeocodeAsync Failure");
				return null;
			}
			finally
			{
				_nominatimThrottle.Release();
			}
		}

		private static string ParagraphSplitPattern => @"\n[ \t]*\n+";
		private static readonly Regex _paragraphSplitRegex = new(ParagraphSplitPattern, RegexOptions.Compiled);

		private static string WhitespaceCleanupPattern => @"[ \t]{2,}";
		private static readonly Regex _whitespaceCleanupRegex = new(WhitespaceCleanupPattern, RegexOptions.Compiled);

		private static string MultipleSpacesPattern => @"[ \t]+";
		private static readonly Regex _multipleSpacesRegex = new(MultipleSpacesPattern, RegexOptions.Compiled);

		private static string MultipleNewlinesPattern => @"\n\s*\n+";
		private static readonly Regex _multipleNewlinesRegex = new(MultipleNewlinesPattern, RegexOptions.Compiled);

		private static string ExpirationExtractionPattern => @"(?:until|valid to)\s+([A-Za-z0-9\s:]+?)(?:\.|,|\n|$)";
		private static readonly Regex _expirationExtractionRegex = new(ExpirationExtractionPattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);

		private static string GuidPattern => @"id=([a-f0-9\-]+)";
		private static readonly Regex _guidRegex = new(GuidPattern, RegexOptions.Compiled);

		private static string ThreeOrMoreNewlinesPattern => @"\n{3,}";
		private static readonly Regex _threeOrMoreNewlinesRegex = new(ThreeOrMoreNewlinesPattern, RegexOptions.Compiled);

		private static string MetOfficePattern => @"(.*?) affecting (.*?)(?: valid from (.*?) to (.*))?$";
		private static readonly Regex _metOfficeRegex = new(MetOfficePattern, RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

		private static string BomIdPattern => @"ID[A-Z]\d{5}";
		private static readonly Regex _bomIdRegex = new(BomIdPattern, RegexOptions.Compiled);

		private static string BomTitlePrefixPattern => @"^\d{1,2}/\d{2}:\d{2}(?:\s+[A-Za-z]+){1,2}\s+";
		private static readonly Regex _bomTitlePrefixRegex = new(BomTitlePrefixPattern, RegexOptions.Compiled);

		private static string TitleForRegionPattern => @"^(.*?)\s+for\s+(.*)$";
		private static readonly Regex _titleForRegionRegex = new(TitleForRegionPattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);

		private static string FtpPasvPattern => @"\((\d+),(\d+),(\d+),(\d+),(\d+),(\d+)\)";
		private static readonly Regex _ftpPasvRegex = new(FtpPasvPattern, RegexOptions.Compiled);

		public static async Task<List<WeatherAlert>> GetAlertsAsync(double lat, double lon, string cityName, string country, HashSet<string> dismissedAlerts, int alertFilterLevel)
		{
			if (alertFilterLevel == 0) return [];

			// Snapshot the HashSet on the calling (UI) thread before handing it off to the background thread pool
			HashSet<string> dismissedSnapshot = dismissedAlerts?.ToHashSet() ?? [];

			return await Task.Run<List<WeatherAlert>>(async () =>
			{
				try
				{
					string cUpper = country.ToUpperInvariant();
					List<WeatherAlert> alerts = [];
					if (cUpper == "USA" || cUpper == "UNITED STATES" || cUpper == "US")
						alerts = await GetUsaAlertsAsync(lat, lon, dismissedSnapshot, alertFilterLevel);
					else if (cUpper == "CANADA" || cUpper == "CA")
						alerts = await GetCanadaAlertsAsync(lat, lon, dismissedSnapshot, alertFilterLevel);
					else if (cUpper == "AUSTRALIA" || cUpper == "AU")
						alerts = await GetAustraliaAlertsAsync(lat, lon, cityName, dismissedSnapshot, alertFilterLevel);
					else if (cUpper == "UK" || cUpper == "UNITED KINGDOM" || cUpper == "GB")
						alerts = await GetUkAlertsAsync(lat, lon, cityName, dismissedSnapshot, alertFilterLevel);
					else if (cUpper == "NEW ZEALAND" || cUpper == "NZ")
						alerts = await GetNewZealandAlertsAsync(lat, lon, dismissedSnapshot, alertFilterLevel);

					return [.. alerts.OrderByDescending(a => a.SeverityLevel)];
			}
				catch (Exception ex)
				{
					System.Diagnostics.Debug.WriteLine($"Alert fetch error ({country}): {ex.Message}");
					App.LogCrash(ex, $"AlertService.GetAlertsAsync Failure ({country})");
					return [];
				}
			});
		}

		private const string UkMeteoAlarmAtomUrl = "https://feeds.meteoalarm.org/feeds/meteoalarm-legacy-atom-united-kingdom";
		private const string UkMetOfficeRssUrl = "https://www.metoffice.gov.uk/public/data/PWSCache/WarningsRSS/Region/UK";
		private const string UkMetOfficeWarningsPage = "https://weather.metoffice.gov.uk/warnings-and-advice/uk-warnings";

		private static string GetUkAtomUrl()
		{
#if DEBUG
			string? overrideUrl = Environment.GetEnvironmentVariable("SKYPEEK_UK_ATOM_URL");
			if (!string.IsNullOrWhiteSpace(overrideUrl)) return overrideUrl.Trim();
#endif
			return UkMeteoAlarmAtomUrl;
		}

		private static string GetUkRssUrl()
		{
#if DEBUG
			string? overrideUrl = Environment.GetEnvironmentVariable("SKYPEEK_UK_RSS_URL");
			if (!string.IsNullOrWhiteSpace(overrideUrl)) return overrideUrl.Trim();
#endif
			return UkMetOfficeRssUrl;
		}
		private static readonly TimeSpan _ukFeedCacheTtl = TimeSpan.FromMinutes(2);
		private static readonly SemaphoreSlim _ukFeedThrottle = new(1, 1);
		private static UkFeedCacheEntry? _ukFeedCache;

		private sealed record UkFeedCacheEntry(DateTime FetchedUtc, List<UkRawWarning> Warnings);

		private sealed record UkRawWarning(
			string Identifier,
			int InfoIndex,
			string Title,
			string Description,
			string SentDisplay,
			string RegionsText,
			string WebLink,
			string Severity,
			string ExpiresDisplay,
			DateTimeOffset? ExpiresUtc,
			List<string> Polygons,
			List<string> Circles,
			string SearchableAreaText);

		private static string NormalizeUkMatchString(string? input) =>
			_multipleSpacesRegex.Replace((input ?? "").ToLowerInvariant().Replace("&", "and").Replace(",", "").Replace("-", " "), " ");

		private static string CleanUkTerm(string? input)
		{
			string s = (input ?? "").ToLowerInvariant()
				.Replace("city of ", "").Replace(" city", "")
				.Replace(" council", "").Replace(" unitary authority", "")
				.Replace("&", "and").Replace(",", "").Replace("-", " ").Trim();

			s = _multipleSpacesRegex.Replace(s, " ").Trim();

			return s is "england" or "scotland" or "wales" or "northern ireland" or "united kingdom" or "uk" or "gb" ? "" : s;
		}

		private static async Task<string[]> GetUkMatchTokensAsync(double lat, double lon, string cityName)
		{
			var geo = await GetReverseGeocodeAsync(
				lat.ToString(System.Globalization.CultureInfo.InvariantCulture),
				lon.ToString(System.Globalization.CultureInfo.InvariantCulture));

			List<string> rawTokens = [CleanUkTerm(geo?.City), CleanUkTerm(cityName)];
			if (!string.IsNullOrWhiteSpace(geo?.State))
			{
				foreach (string part in geo.Value.State.Split('|', StringSplitOptions.RemoveEmptyEntries))
				{
					rawTokens.Add(CleanUkTerm(part));
				}
			}

			return [.. rawTokens
				.Where(s => !string.IsNullOrWhiteSpace(s))
				.SelectMany(s => s.Split('/', StringSplitOptions.RemoveEmptyEntries))
				.Select(s => s.Trim())
				.Where(s => !string.IsNullOrWhiteSpace(s))
				.Distinct()];
		}

		private static string ResolveUkSeverity(string title, string? capSeverity, string? awarenessLevel)
		{
			if (!string.IsNullOrWhiteSpace(awarenessLevel))
			{
				string al = awarenessLevel.Trim().ToLowerInvariant();
				if (al.Contains("red") || al.StartsWith("4;", StringComparison.Ordinal)) return "extreme";
				if (al.Contains("orange") || al.Contains("amber") || al.StartsWith("3;", StringComparison.Ordinal)) return "severe";
				if (al.Contains("yellow") || al.StartsWith("2;", StringComparison.Ordinal)) return "moderate";
				if (al.Contains("green") || al.StartsWith("1;", StringComparison.Ordinal)) return "minor";
			}

			if (!string.IsNullOrWhiteSpace(capSeverity))
			{
				string capLower = capSeverity.Trim().ToLowerInvariant();
				if (capLower is "extreme" or "severe" or "moderate" or "minor") return capLower;
			}

			string titleLower = (title ?? "").ToLowerInvariant();
			if (titleLower.Contains("red")) return "extreme";
			if (titleLower.Contains("amber") || titleLower.Contains("orange")) return "severe";
			if (titleLower.Contains("yellow")) return "moderate";
			return "minor";
		}

		private static List<UkRawWarning> ParseUkCapWarnings(byte[] capBytes)
		{
			List<UkRawWarning> results = [];
			XmlDocument capDoc = LoadXmlSafe(capBytes);

			string msgType = capDoc.GetElementsByTagName("msgType", "*")[0]?.InnerText?.Trim() ?? "";
			string status = capDoc.GetElementsByTagName("status", "*")[0]?.InnerText?.Trim() ?? "";
			if (msgType.Equals("Cancel", StringComparison.OrdinalIgnoreCase) ||
				(!string.IsNullOrWhiteSpace(status) && !status.Equals("Actual", StringComparison.OrdinalIgnoreCase)))
			{
				return results;
			}

			string identifier = capDoc.GetElementsByTagName("identifier", "*")[0]?.InnerText?.Trim() ?? "";
			string sentRaw = capDoc.GetElementsByTagName("sent", "*")[0]?.InnerText?.Trim() ?? "";
			string sentDisplay = DateTime.TryParse(sentRaw, out DateTime sentDt) ? sentDt.ToString("MMM d, h:mm tt") : "";

			XmlNodeList infoNodes = capDoc.GetElementsByTagName("info", "*");
			for (int i = 0; i < infoNodes.Count; i++)
			{
				if (infoNodes[i] is not XmlElement infoEl) continue;

				string lang = infoEl.GetElementsByTagName("language", "*")[0]?.InnerText?.Trim() ?? "";
				if (!string.IsNullOrWhiteSpace(lang) && !lang.StartsWith("en", StringComparison.OrdinalIgnoreCase)) continue;

				string expiresRaw = infoEl.GetElementsByTagName("expires", "*")[0]?.InnerText?.Trim() ?? "";
				DateTimeOffset? expiresUtc = DateTimeOffset.TryParse(
					expiresRaw,
					System.Globalization.CultureInfo.InvariantCulture,
					System.Globalization.DateTimeStyles.RoundtripKind,
					out DateTimeOffset parsedExp)
					? parsedExp.ToUniversalTime()
					: null;

				if (expiresUtc.HasValue && expiresUtc.Value < DateTimeOffset.UtcNow) continue;

				string headline = infoEl.GetElementsByTagName("headline", "*")[0]?.InnerText?.Trim() ?? "";
				string eventName = infoEl.GetElementsByTagName("event", "*")[0]?.InnerText?.Trim() ?? "";
				string capDesc = infoEl.GetElementsByTagName("description", "*")[0]?.InnerText?.Trim() ?? "";
				string instruction = infoEl.GetElementsByTagName("instruction", "*")[0]?.InnerText?.Trim() ?? "";
				string capSeverity = infoEl.GetElementsByTagName("severity", "*")[0]?.InnerText?.Trim() ?? "";
				string webLink = infoEl.GetElementsByTagName("web", "*")[0]?.InnerText?.Trim() ?? "";

				string awarenessLevel = "";
				XmlNodeList paramNodes = infoEl.GetElementsByTagName("parameter", "*");
				for (int p = 0; p < paramNodes.Count; p++)
				{
					if (paramNodes[p] is not XmlElement paramEl) continue;
					string valName = paramEl.GetElementsByTagName("valueName", "*")[0]?.InnerText?.Trim() ?? "";
					if (valName.Equals("awareness_level", StringComparison.OrdinalIgnoreCase))
					{
						awarenessLevel = paramEl.GetElementsByTagName("value", "*")[0]?.InnerText?.Trim() ?? "";
						break;
					}
				}

				string title = !string.IsNullOrWhiteSpace(headline)
					? headline
					: (!string.IsNullOrWhiteSpace(eventName) ? eventName : "Weather Warning");

				List<string> polygons = [];
				List<string> circles = [];
				List<string> areaDescs = [];

				XmlNodeList areaNodes = infoEl.GetElementsByTagName("area", "*");
				for (int a = 0; a < areaNodes.Count; a++)
				{
					if (areaNodes[a] is not XmlElement areaEl) continue;

					string areaDesc = areaEl.GetElementsByTagName("areaDesc", "*")[0]?.InnerText?.Trim() ?? "";
					if (!string.IsNullOrWhiteSpace(areaDesc))
					{
						foreach (string part in areaDesc.Split('|', StringSplitOptions.RemoveEmptyEntries))
						{
							string cleanedArea = part.Trim();
							if (!string.IsNullOrWhiteSpace(cleanedArea) && !areaDescs.Contains(cleanedArea, StringComparer.OrdinalIgnoreCase))
							{
								areaDescs.Add(cleanedArea);
							}
						}
					}

					XmlNodeList polyNodes = areaEl.GetElementsByTagName("polygon", "*");
					for (int p = 0; p < polyNodes.Count; p++)
					{
						string poly = polyNodes[p]?.InnerText?.Trim() ?? "";
						if (!string.IsNullOrWhiteSpace(poly)) polygons.Add(poly);
					}

					XmlNodeList circleNodes = areaEl.GetElementsByTagName("circle", "*");
					for (int c = 0; c < circleNodes.Count; c++)
					{
						string circ = circleNodes[c]?.InnerText?.Trim() ?? "";
						if (!string.IsNullOrWhiteSpace(circ)) circles.Add(circ);
					}
				}

				string detailedDesc = capDesc;
				if (!string.IsNullOrWhiteSpace(instruction) && !detailedDesc.Contains(instruction, StringComparison.OrdinalIgnoreCase))
				{
					detailedDesc = string.IsNullOrWhiteSpace(detailedDesc) ? instruction : $"{detailedDesc}\n\nAction: {instruction}";
				}
				if (string.IsNullOrWhiteSpace(detailedDesc)) detailedDesc = title;

				string regionsText = areaDescs.Count > 0 ? string.Join(", ", areaDescs) : "";
				string severity = ResolveUkSeverity($"{title} {eventName}", capSeverity, awarenessLevel);
				string expiresDisplay = expiresUtc.HasValue ? FormatExpirationDate(expiresRaw) : ExtractExpirationFromText(detailedDesc);
				string resolvedLink = !string.IsNullOrWhiteSpace(webLink) ? webLink : UkMetOfficeWarningsPage;
				string searchable = NormalizeUkMatchString($"{title} {eventName} {regionsText} {detailedDesc}");

				results.Add(new UkRawWarning(
					identifier,
					i,
					title,
					detailedDesc,
					sentDisplay,
					regionsText,
					resolvedLink,
					severity,
					expiresDisplay,
					expiresUtc,
					polygons,
					circles,
					searchable));
			}

			return results;
		}

		private static async Task<List<UkRawWarning>?> GetOrFetchUkCapWarningsAsync()
		{
			string atomUrl = GetUkAtomUrl();
			bool bypassCache = !string.Equals(atomUrl, UkMeteoAlarmAtomUrl, StringComparison.OrdinalIgnoreCase);

			var cached = _ukFeedCache;
			if (!bypassCache && cached != null && (DateTime.UtcNow - cached.FetchedUtc) < _ukFeedCacheTtl)
			{
				return cached.Warnings;
			}

			await _ukFeedThrottle.WaitAsync();
			try
			{
				cached = _ukFeedCache;
				if (!bypassCache && cached != null && (DateTime.UtcNow - cached.FetchedUtc) < _ukFeedCacheTtl)
				{
					return cached.Warnings;
				}

				using HttpResponseMessage atomResponse = await SendWithRetryAsync(() =>
				{
					HttpRequestMessage req = new(HttpMethod.Get, atomUrl);
					req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
					req.Headers.TryAddWithoutValidation("Accept", "application/atom+xml, application/xml, text/xml");
					return req;
				});
				if (!atomResponse.IsSuccessStatusCode)
				{
					System.Diagnostics.Debug.WriteLine($"[UK ALERTS] MeteoAlarm Atom HTTP Status: {atomResponse.StatusCode}");
					return null;
				}

				byte[] atomBytes = await atomResponse.Content.ReadAsByteArrayAsync();
				XmlDocument atomDoc = LoadXmlSafe(atomBytes);
				XmlNodeList entries = atomDoc.GetElementsByTagName("entry", "*");

				HashSet<string> capUrls = new(StringComparer.OrdinalIgnoreCase);
				DateTimeOffset nowUtc = DateTimeOffset.UtcNow;

				for (int i = 0; i < entries.Count; i++)
				{
					if (entries[i] is not XmlElement entry) continue;

					string entryMsgType = entry.GetElementsByTagName("msgType", "*")[0]?.InnerText?.Trim() ?? "";
					if (entryMsgType.Equals("Cancel", StringComparison.OrdinalIgnoreCase)) continue;

					string entryExpires = entry.GetElementsByTagName("expires", "*")[0]?.InnerText?.Trim() ?? "";
					if (DateTimeOffset.TryParse(entryExpires, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out DateTimeOffset expDt) &&
						expDt.ToUniversalTime() < nowUtc)
					{
						continue;
					}

					string? capHref = null;
					XmlNodeList links = entry.GetElementsByTagName("link", "*");
					for (int l = 0; l < links.Count; l++)
					{
						if (links[l] is not XmlElement linkEl) continue;
						string href = linkEl.GetAttribute("href").Trim();
						if (string.IsNullOrWhiteSpace(href)) continue;

						string type = linkEl.GetAttribute("type").Trim();
						if (type.Equals("application/cap+xml", StringComparison.OrdinalIgnoreCase))
						{
							capHref = href;
							break;
						}
						if (capHref == null && href.Contains("/api/v1/warnings/", StringComparison.OrdinalIgnoreCase))
						{
							capHref = href;
						}
					}

					if (!string.IsNullOrWhiteSpace(capHref))
					{
						capUrls.Add(capHref);
						if (capUrls.Count >= 50) break;
					}
				}

				System.Diagnostics.Debug.WriteLine($"[UK ALERTS] MeteoAlarm Atom listed {entries.Count} entries ({capUrls.Count} unique CAP URLs).");

				List<UkRawWarning> fetched = [];
				int capFetchFailures = 0;

				foreach (string capUrl in capUrls)
				{
					try
					{
						using HttpResponseMessage capResponse = await SendWithRetryAsync(() =>
						{
							HttpRequestMessage req = new(HttpMethod.Get, capUrl);
							req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
							req.Headers.TryAddWithoutValidation("Accept", "application/cap+xml, application/xml, text/xml");
							return req;
						}, maxAttempts: 2, attemptTimeoutSeconds: 15);
						if (!capResponse.IsSuccessStatusCode)
						{
							capFetchFailures++;
							continue;
						}

						byte[] capBytes = await capResponse.Content.ReadAsByteArrayAsync();
						if (capBytes.Length == 0) continue;

						fetched.AddRange(ParseUkCapWarnings(capBytes));
					}
					catch (Exception ex)
					{
						capFetchFailures++;
						System.Diagnostics.Debug.WriteLine($"[UK ALERTS] CAP parse failure ({capUrl}): {ex.Message}");
					}
				}

				if (capUrls.Count > 0 && capFetchFailures == capUrls.Count)
				{
					return null;
				}

				if (!bypassCache)
				{
					_ukFeedCache = new UkFeedCacheEntry(DateTime.UtcNow, fetched);
				}
				System.Diagnostics.Debug.WriteLine($"[UK ALERTS] Parsed {fetched.Count} active MeteoAlarm CAP warning blocks.");
				return fetched;
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"[UK ALERTS] MeteoAlarm fetch failed: {ex.Message}");
				App.LogCrash(ex, "AlertService.GetOrFetchUkCapWarningsAsync Failure");
				return null;
			}
			finally
			{
				_ukFeedThrottle.Release();
			}
		}

		private static async Task<List<WeatherAlert>> GetUkRssFallbackAlertsAsync(double lat, double lon, string cityName, HashSet<string> dismissedAlerts, int alertFilterLevel)
		{
			List<WeatherAlert> alerts = [];
			string[] matchTokens = await GetUkMatchTokensAsync(lat, lon, cityName);
			if (matchTokens.Length == 0) return alerts;

			try
			{
				string ukRssUrl = GetUkRssUrl();
				using HttpResponseMessage response = await SendWithRetryAsync(() =>
				{
					HttpRequestMessage req = new(HttpMethod.Get, ukRssUrl);
					req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
					req.Headers.TryAddWithoutValidation("Accept", "application/rss+xml, application/xml, text/xml");
					return req;
				});
				if (!response.IsSuccessStatusCode) return alerts;

				byte[] xmlBytes = await response.Content.ReadAsByteArrayAsync();
				XmlDocument xmlDoc = LoadXmlSafe(xmlBytes);
				XmlNodeList items = xmlDoc.GetElementsByTagName("item");

				foreach (XmlNode item in items)
				{
					string title = item.SelectSingleNode("title")?.InnerText ?? "Unknown Warning";
					string description = item.SelectSingleNode("description")?.InnerText ?? "No description provided.";
					string link = item.SelectSingleNode("link")?.InnerText ?? "";

					string titleLower = NormalizeUkMatchString(title);
					string descLower = NormalizeUkMatchString(description);

					Match match = _metOfficeRegex.Match(description);
					string affectedAuthoritiesLower = match.Success ? NormalizeUkMatchString(match.Groups[2].Value) : descLower;

					bool affectsLocation = matchTokens.Any(token =>
					{
						string pattern = $@"\b{Regex.Escape(token)}\b";
						return Regex.IsMatch(titleLower, pattern) || Regex.IsMatch(affectedAuthoritiesLower, pattern);
					});

					if (!affectsLocation) continue;

					string guid = _guidRegex.Match(link).Groups[1].Value;
					string pubDate = item.SelectSingleNode("pubDate")?.InnerText ?? "";
					string alertId = !string.IsNullOrWhiteSpace(guid) ? $"UKMET_{guid}" : $"UKMET_{title}_{pubDate}".Replace(" ", "_");

					if ((dismissedAlerts != null && dismissedAlerts.Contains(alertId)) || alerts.Any(a => a.Id == alertId)) continue;

					string severity = ResolveUkSeverity(title, null, null);
					if (GetSeverityLevel(severity) < alertFilterLevel) continue;

					string? payloadColor = item.SelectSingleNode("color")?.InnerText;
					string formattedDesc = FormatAlertDescription(description);
					string expiresTime = ExtractExpirationFromText(titleLower + " " + descLower);

					if (match.Success)
					{
						string summary = match.Groups[1].Value.Trim();
						string regions = match.Groups[2].Value.Trim();
						formattedDesc = _threeOrMoreNewlinesRegex.Replace($"{summary}\n\nRegions and local authorities affected:\n{regions}".Trim(), "\n\n");

						if (match.Groups[4].Success && !string.IsNullOrWhiteSpace(match.Groups[4].Value))
						{
							expiresTime = match.Groups[4].Value.Trim();
						}
					}

					DateTimeOffset? expiresUtc = TryParseExpirationUtc(expiresTime);
					if (expiresUtc.HasValue && expiresUtc.Value <= DateTimeOffset.UtcNow) continue;

					alerts.Add(new WeatherAlert
					{
						Id = alertId,
						Event = CapitalizeFirst(title),
						Sender = "Met Office",
						Description = formattedDesc + (string.IsNullOrWhiteSpace(link) ? "" : $"\n\nMore info: {link}") + $"\n\nExpires: {expiresTime}",
						SeverityColor = GetColorForSeverity(severity, payloadColor),
						SeverityLevel = GetSeverityLevel(severity),
						ExpiresUtc = expiresUtc
					});
				}
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"[UK ALERTS] Met Office RSS fallback exception: {ex.Message}");
				App.LogCrash(ex, "AlertService.GetUkRssFallbackAlertsAsync Failure");
			}

			return alerts;
		}

		private static async Task<List<WeatherAlert>> GetUkAlertsAsync(double lat, double lon, string cityName, HashSet<string> dismissedAlerts, int alertFilterLevel)
		{
			List<WeatherAlert> alerts = [];
			System.Diagnostics.Debug.WriteLine($"[UK ALERTS] Starting fetch for {cityName} (Lat: {lat}, Lon: {lon})");

			List<UkRawWarning>? capWarnings = await GetOrFetchUkCapWarningsAsync();
			if (capWarnings == null)
			{
				System.Diagnostics.Debug.WriteLine("[UK ALERTS] MeteoAlarm CAP unavailable; falling back to Met Office RSS.");
				return await GetUkRssFallbackAlertsAsync(lat, lon, cityName, dismissedAlerts, alertFilterLevel);
			}

			string[]? matchTokens = null;
			DateTimeOffset nowUtc = DateTimeOffset.UtcNow;

			foreach (UkRawWarning w in capWarnings)
			{
				if (w.ExpiresUtc.HasValue && w.ExpiresUtc.Value <= nowUtc) continue;
				if (GetSeverityLevel(w.Severity) < alertFilterLevel) continue;

				bool hasGeometry = w.Polygons.Count > 0 || w.Circles.Count > 0;
				if (hasGeometry)
				{
					bool inside = w.Polygons.Any(poly => IsPointInOrNearPolygon(lat, lon, poly)) ||
								  w.Circles.Any(circle => IsPointInCircle(lat, lon, circle));
					if (!inside)
					{
						System.Diagnostics.Debug.WriteLine($"[UK ALERTS] SKIPPING '{w.Title}' (Outside {w.Polygons.Count} polygons / {w.Circles.Count} circles)");
						continue;
					}
				}
				else
				{
					matchTokens ??= await GetUkMatchTokensAsync(lat, lon, cityName);
					if (matchTokens.Length == 0 || !matchTokens.Any(token => Regex.IsMatch(w.SearchableAreaText, $@"\b{Regex.Escape(token)}\b")))
					{
						System.Diagnostics.Debug.WriteLine($"[UK ALERTS] SKIPPING '{w.Title}' (No geometry and no token match)");
						continue;
					}
				}

				string alertId = !string.IsNullOrWhiteSpace(w.Identifier)
					? (w.InfoIndex == 0 ? $"UKMET_{w.Identifier}" : $"UKMET_{w.Identifier}_{w.InfoIndex}").Replace(" ", "_")
					: $"UKMET_{w.Title}_{w.SentDisplay}".Replace(" ", "_");

				if ((dismissedAlerts != null && dismissedAlerts.Contains(alertId)) || alerts.Any(a => a.Id == alertId)) continue;

				System.Diagnostics.Debug.WriteLine($"[UK ALERTS] MATCHED '{w.Title}' (Severity: {w.Severity}, Geometry: {hasGeometry})");

				StringBuilder descBuilder = new(FormatAlertDescription(w.Description));
				if (!string.IsNullOrWhiteSpace(w.SentDisplay)) descBuilder.Append("\n\nIssued: ").Append(w.SentDisplay);
				if (!string.IsNullOrWhiteSpace(w.RegionsText)) descBuilder.Append("\n\nRegions affected:\n").Append(w.RegionsText);
				descBuilder.Append("\n\nMore info: ").Append(w.WebLink);
				descBuilder.Append("\nSource: Met Office via https://www.meteoalarm.org");
				descBuilder.Append("\n\nExpires: ").Append(w.ExpiresDisplay);

				alerts.Add(new WeatherAlert
				{
					Id = alertId,
					Event = CapitalizeFirst(w.Title),
					Sender = "Met Office",
					Description = _threeOrMoreNewlinesRegex.Replace(descBuilder.ToString().Trim(), "\n\n"),
					SeverityColor = GetColorForSeverity(w.Severity, null),
					SeverityLevel = GetSeverityLevel(w.Severity),
					ExpiresUtc = w.ExpiresUtc
				});
			}

			System.Diagnostics.Debug.WriteLine($"[UK ALERTS] Finished. Returning {alerts.Count} total alerts.");
			return alerts;
		}

		private static async Task<List<WeatherAlert>> GetUsaAlertsAsync(double lat, double lon, HashSet<string> dismissedAlerts, int alertFilterLevel)
		{
			List<WeatherAlert> alerts = [];
			string alertsUrl = $"https://api.weather.gov/alerts/active?point={Math.Round(lat, 4).ToString(System.Globalization.CultureInfo.InvariantCulture)},{Math.Round(lon, 4).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
			using HttpResponseMessage response = await SendWithRetryAsync(() =>
			{
				HttpRequestMessage req = new(HttpMethod.Get, alertsUrl);
				req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
				req.Headers.TryAddWithoutValidation("Accept", "application/geo+json");
				return req;
			});
			if (!response.IsSuccessStatusCode) return alerts;

			string json = await response.Content.ReadAsStringAsync();
			using JsonDocument doc = JsonDocument.Parse(json);
			if (doc.RootElement.TryGetProperty("features", out JsonElement features) && features.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement feature in features.EnumerateArray())
				{
					if (!feature.TryGetProperty("properties", out JsonElement props)) continue;
					string evName = props.TryGetProperty("event", out JsonElement evProp) && evProp.ValueKind == JsonValueKind.String ? evProp.GetString() ?? "Unknown" : "Unknown";
					string expiresTime = props.TryGetProperty("expires", out JsonElement expProp) && expProp.ValueKind == JsonValueKind.String ? expProp.GetString() ?? "NoExp" : "NoExp";
					DateTimeOffset? expiresUtc = TryParseExpirationUtc(expiresTime);
					if (expiresUtc.HasValue && expiresUtc.Value <= DateTimeOffset.UtcNow) continue;

					string alertId = $"NWS_{evName}_{expiresTime}".Replace(" ", "_");

					if ((dismissedAlerts != null && dismissedAlerts.Contains(alertId)) || alerts.Any(a => a.Id == alertId)) continue;

					string severity = props.TryGetProperty("severity", out JsonElement sevProp) && sevProp.ValueKind == JsonValueKind.String ? sevProp.GetString() ?? "" : "";
					if (GetSeverityLevel(severity) < alertFilterLevel) continue;

					string? payloadColor = props.TryGetProperty("color", out JsonElement colProp) && colProp.ValueKind == JsonValueKind.String ? colProp.GetString() : null;
					if (string.IsNullOrWhiteSpace(payloadColor) && props.TryGetProperty("parameters", out JsonElement paramProps))
					{
						if (paramProps.TryGetProperty("color", out JsonElement colorArr) && colorArr.ValueKind == JsonValueKind.Array && colorArr.GetArrayLength() > 0)
							payloadColor = colorArr[0].GetString();
						else if (paramProps.TryGetProperty("eventColor", out JsonElement evColorArr) && evColorArr.ValueKind == JsonValueKind.Array && evColorArr.GetArrayLength() > 0)
							payloadColor = evColorArr[0].GetString();
					}

					alerts.Add(new WeatherAlert
					{
						Id = alertId,
						Event = CapitalizeFirst(evName),
						Sender = props.TryGetProperty("senderName", out JsonElement senderProp) && senderProp.ValueKind == JsonValueKind.String ? senderProp.GetString() ?? "National Weather Service" : "National Weather Service",
						Description = FormatAlertDescription(props.TryGetProperty("description", out JsonElement descProp) && descProp.ValueKind != JsonValueKind.Null ? descProp.GetString() : null) + $" Expires: {FormatExpirationDate(expiresTime)}",
						SeverityColor = GetColorForSeverity(severity, payloadColor),
						SeverityLevel = GetSeverityLevel(severity),
						ExpiresUtc = expiresUtc
					});
				}
			}

			return alerts;
		}

		private const string BomFtpHost = "ftp.bom.gov.au";
		private const int BomFtpPort = 21;
		private const string BomFtpDirectory = "/anon/gen/fwo";
		private static readonly TimeSpan _bomStateCacheTtl = TimeSpan.FromMinutes(2);
		private static readonly TimeSpan _bomHierarchyCacheTtl = TimeSpan.FromHours(24);
		private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, BomStateFeedCacheEntry> _bomStateFeedCache = new(StringComparer.OrdinalIgnoreCase);
		private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, BomAreaHierarchyCacheEntry> _bomHierarchyCache = new(StringComparer.OrdinalIgnoreCase);
		private static readonly SemaphoreSlim _bomFtpThrottle = new(1, 1);

		private sealed record BomStateFeedCacheEntry(DateTime FetchedUtc, List<BomRawWarning> Warnings);

		private sealed record BomAreaHierarchyCacheEntry(
			DateTime FetchedUtc,
			Dictionary<string, (HashSet<string> Aacs, HashSet<string> DistrictNames)> LookupByName);

		private sealed record BomRawWarning(
			string ProductId,
			string Identifier,
			int InfoIndex,
			string Title,
			string RegionText,
			string Description,
			string Link,
			string PubDate,
			string Severity,
			string? PayloadColor,
			string ExpiresDisplay,
			DateTimeOffset? ExpiresUtc,
			List<string> Polygons,
			List<string> Circles,
			List<string> Geocodes,
			string SearchableAreaText);

		private sealed class BomFtpClient : IDisposable
		{
			private TcpClient? _controlClient;
			private NetworkStream? _controlStream;
			private StreamReader? _reader;
			private StreamWriter? _writer;
			private string _directory = BomFtpDirectory;
			private bool _disposed;

			private static bool IsTransientFtpException(Exception ex) =>
				ex is OperationCanceledException ||
				ex is TimeoutException ||
				ex is SocketException ||
				(ex is IOException && ex is not InvalidDataException);

			public async Task ConnectAndOpenDirectoryAsync(string directory, int maxAttempts = 3)
			{
				_directory = directory;
				ResetConnection();
				await ExecuteWithRetryAsync(() => Task.FromResult(true), maxAttempts);
			}

			public Task<byte[]?> DownloadBytesAsync(string remoteFileName, int maxAttempts = 2) =>
				ExecuteWithRetryAsync(() => TransferDataOnceAsync($"RETR {remoteFileName}"), maxAttempts);

			public Task<List<string>> ListFilesAsync(string? pattern = null, int maxAttempts = 3) =>
				ExecuteWithRetryAsync<List<string>>(async () =>
				{
					string command = string.IsNullOrWhiteSpace(pattern) ? "NLST" : $"NLST {pattern}";
					byte[]? bytes = await TransferDataOnceAsync(command);
					if (bytes == null || bytes.Length == 0) return [];

					string listing = Encoding.ASCII.GetString(bytes);
					List<string> files = [];
					foreach (string rawLine in listing.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
					{
						string trimmed = rawLine.Trim();
						if (trimmed.Length == 0) continue;
						int lastSlash = trimmed.LastIndexOf('/');
						files.Add(lastSlash >= 0 ? trimmed[(lastSlash + 1)..] : trimmed);
					}
					return files;
				}, maxAttempts);

			private async Task<T> ExecuteWithRetryAsync<T>(Func<Task<T>> operation, int maxAttempts)
			{
				ObjectDisposedException.ThrowIf(_disposed, this);
				Exception? lastException = null;

				for (int attempt = 1; attempt <= maxAttempts; attempt++)
				{
					try
					{
						if (_controlClient == null || !_controlClient.Connected || _writer == null || _reader == null)
						{
							await ConnectOnceAsync(_directory);
						}

						return await operation();
					}
					catch (Exception ex) when (IsTransientFtpException(ex))
					{
						lastException = ex;
						ResetConnection();

						if (attempt < maxAttempts)
						{
							await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt * attempt));
							continue;
						}

						throw;
					}
				}

				throw lastException ?? new TimeoutException($"FTP operation failed after {maxAttempts} attempts.");
			}

			private async Task ConnectOnceAsync(string directory)
			{
				TcpClient controlClient = new();
				_controlClient = controlClient;

				using (CancellationTokenSource connectCts = new(TimeSpan.FromSeconds(10)))
				{
					try
					{
						await controlClient.ConnectAsync(BomFtpHost, BomFtpPort, connectCts.Token);
					}
					catch (OperationCanceledException ex) when (connectCts.IsCancellationRequested)
					{
						throw new TimeoutException($"FTP connect to '{BomFtpHost}:{BomFtpPort}' timed out after 10s.", ex);
					}
				}

				_controlStream = controlClient.GetStream();
				_reader = new StreamReader(_controlStream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
				_writer = new StreamWriter(_controlStream, Encoding.ASCII, bufferSize: 1024, leaveOpen: true) { NewLine = "\r\n" };

				var (bannerCode, bannerMsg) = await ReadResponseAsync();
				if (bannerCode != 220) throw new IOException($"FTP banner error ({bannerCode}): {bannerMsg}");

				var (userCode, userMsg) = await SendCommandAsync("USER anonymous");
				if (userCode == 331)
				{
					var (passCode, passMsg) = await SendCommandAsync("PASS skypeek@users.noreply.github.com");
					if (passCode != 230) throw new IOException($"FTP PASS failed ({passCode}): {passMsg}");
				}
				else if (userCode != 230)
				{
					throw new IOException($"FTP USER failed ({userCode}): {userMsg}");
				}

				var (typeCode, typeMsg) = await SendCommandAsync("TYPE I");
				if (typeCode != 200) throw new IOException($"FTP TYPE I failed ({typeCode}): {typeMsg}");

				var (cwdCode, cwdMsg) = await SendCommandAsync($"CWD {directory}");
				if (cwdCode != 250) throw new IOException($"FTP CWD failed ({cwdCode}): {cwdMsg}");
			}

			private async Task<byte[]?> TransferDataOnceAsync(string command)
			{
				var (pasvCode, pasvMsg) = await SendCommandAsync("PASV");
				if (pasvCode != 227) throw new IOException($"FTP PASV failed ({pasvCode}): {pasvMsg}");

				var (dataIp, dataPort) = ParsePasvEndpoint(pasvMsg);
				using TcpClient dataClient = new();
				using (CancellationTokenSource connectCts = new(TimeSpan.FromSeconds(10)))
				{
					try
					{
						await dataClient.ConnectAsync(dataIp, dataPort, connectCts.Token);
					}
					catch (OperationCanceledException ex) when (connectCts.IsCancellationRequested)
					{
						throw new TimeoutException($"FTP data connect for '{command}' to '{dataIp}:{dataPort}' timed out after 10s.", ex);
					}
				}

				var (cmdCode, cmdMsg) = await SendCommandAsync(command);
				if (cmdCode != 125 && cmdCode != 150)
				{
					if (cmdCode >= 400 && cmdCode < 500)
					{
						throw new IOException($"FTP transient error for '{command}' ({cmdCode}): {cmdMsg}");
					}
					System.Diagnostics.Debug.WriteLine($"[AU ALERTS] FTP '{command}' returned {cmdCode}: {cmdMsg}");
					return null;
				}

				byte[] data;
				using (NetworkStream dataStream = dataClient.GetStream())
				using (MemoryStream ms = new())
				using (CancellationTokenSource readCts = new(TimeSpan.FromSeconds(20)))
				{
					byte[] buffer = new byte[8192];
					const int maxBytes = 8 * 1024 * 1024;
					try
					{
						int read;
						while ((read = await dataStream.ReadAsync(buffer, readCts.Token)) > 0)
						{
							if (ms.Length + read > maxBytes) throw new InvalidDataException($"FTP transfer '{command}' exceeded size limit.");
							ms.Write(buffer, 0, read);
						}
					}
					catch (OperationCanceledException ex) when (readCts.IsCancellationRequested)
					{
						throw new TimeoutException($"FTP transfer '{command}' timed out after 20s.", ex);
					}
					data = ms.ToArray();
				}

				dataClient.Close();
				var (doneCode, doneMsg) = await ReadResponseAsync();
				if (doneCode != 226 && doneCode != 250)
				{
					throw new IOException($"FTP completion failed ({doneCode}): {doneMsg}");
				}

				return data;
			}

			private (string Ip, int Port) ParsePasvEndpoint(string pasvMessage)
			{
				Match m = _ftpPasvRegex.Match(pasvMessage);
				if (!m.Success) throw new IOException($"Unable to parse FTP PASV response: '{pasvMessage}'");

				int h1 = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
				int h2 = int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
				int h3 = int.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
				int h4 = int.Parse(m.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture);
				int p1 = int.Parse(m.Groups[5].Value, System.Globalization.CultureInfo.InvariantCulture);
				int p2 = int.Parse(m.Groups[6].Value, System.Globalization.CultureInfo.InvariantCulture);
				int port = (p1 << 8) + p2;

				bool isUnroutable = h1 == 0 || h1 == 10 || h1 == 127 || (h1 == 172 && h2 >= 16 && h2 <= 31) || (h1 == 192 && h2 == 168);
				string ip = isUnroutable
					? ((System.Net.IPEndPoint?)_controlClient?.Client.RemoteEndPoint)?.Address.ToString() ?? BomFtpHost
					: $"{h1}.{h2}.{h3}.{h4}";

				return (ip, port);
			}

			private async Task<(int Code, string Message)> SendCommandAsync(string command)
			{
				if (_writer == null) throw new InvalidOperationException("FTP client is not connected.");
				using CancellationTokenSource cts = new(TimeSpan.FromSeconds(15));
				try
				{
					await _writer.WriteLineAsync(command.AsMemory(), cts.Token);
					await _writer.FlushAsync(cts.Token);
				}
				catch (OperationCanceledException ex) when (cts.IsCancellationRequested)
				{
					throw new TimeoutException($"FTP command '{command}' timed out after 15s.", ex);
				}
				return await ReadResponseAsync();
			}

			private async Task<(int Code, string Message)> ReadResponseAsync()
			{
				if (_reader == null) throw new InvalidOperationException("FTP client is not connected.");
				using CancellationTokenSource cts = new(TimeSpan.FromSeconds(15));
				string? firstLine;
				try
				{
					firstLine = await _reader.ReadLineAsync(cts.Token);
				}
				catch (OperationCanceledException ex) when (cts.IsCancellationRequested)
				{
					throw new TimeoutException("FTP response read timed out after 15s.", ex);
				}
				if (string.IsNullOrEmpty(firstLine) || firstLine.Length < 3 ||
					!int.TryParse(firstLine.AsSpan(0, 3), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int code))
				{
					throw new IOException($"Invalid FTP response: '{firstLine ?? "<EOF>"}'");
				}

				StringBuilder sb = new(firstLine);
				if (firstLine.Length >= 4 && firstLine[3] == '-')
				{
					string endPrefix = firstLine[..3] + " ";
					while (true)
					{
						string? line;
						try
						{
							line = await _reader.ReadLineAsync(cts.Token);
						}
						catch (OperationCanceledException ex) when (cts.IsCancellationRequested)
						{
							throw new TimeoutException("Multi-line FTP response read timed out after 15s.", ex);
						}
						if (line == null) throw new IOException("Unexpected EOF during multi-line FTP response.");
						sb.Append('\n').Append(line);
						if (line.StartsWith(endPrefix, StringComparison.Ordinal)) break;
					}
				}

				return (code, sb.ToString());
			}

			private void ResetConnection()
			{
				try { _writer?.Dispose(); } catch { }
				try { _reader?.Dispose(); } catch { }
				try { _controlStream?.Dispose(); } catch { }
				try { _controlClient?.Dispose(); } catch { }
				_writer = null;
				_reader = null;
				_controlStream = null;
				_controlClient = null;
			}

			public void Dispose()
			{
				if (_disposed) return;
				_disposed = true;
				try
				{
					if (_controlClient != null && _controlClient.Connected && _writer != null)
					{
						_controlClient.SendTimeout = 1000;
						_writer.WriteLine("QUIT");
						_writer.Flush();
					}
				}
				catch { }
				ResetConnection();
			}
		}

		private static XmlDocument LoadXmlSafe(byte[] xmlBytes)
		{
			using MemoryStream ms = new(xmlBytes);
			XmlReaderSettings settings = new()
			{
				DtdProcessing = DtdProcessing.Prohibit,
				XmlResolver = null
			};
			using XmlReader reader = XmlReader.Create(ms, settings);
			XmlDocument doc = new();
			doc.Load(reader);
			return doc;
		}

		private static string NormalizeAuSearchText(string? input) =>
			_multipleSpacesRegex.Replace((input ?? "").ToLowerInvariant().Replace("&", "and").Replace(",", "").Replace("-", " "), " ");

		private static string CleanAuTerm(string? input)
		{
			string s = (input ?? "").ToLowerInvariant()
				.Replace("city of ", "").Replace(" city", "")
				.Replace("shire of ", "").Replace(" shire", "")
				.Replace("council of ", "").Replace(" council", "")
				.Replace(" regional", "").Replace(" municipality", "")
				.Replace("&", "and").Replace(",", "").Replace("-", " ").Trim();
			s = _multipleSpacesRegex.Replace(s, " ").Trim();
			return s is "new south wales" or "nsw" or "victoria" or "vic" or "queensland" or "qld" or "western australia" or "wa" or "south australia" or "sa" or "tasmania" or "tas" or "northern territory" or "nt" or "australian capital territory" or "act" or "australia" or "au" ? "" : s;
		}

		private static string NormalizeBomLink(string? link, string productId)
		{
			if (!string.IsNullOrWhiteSpace(link))
			{
				string trimmed = link.Trim();
				if (trimmed.StartsWith("http://www.bom.gov.au/", StringComparison.OrdinalIgnoreCase))
				{
					return "https://" + trimmed["http://".Length..];
				}
				return trimmed;
			}

			return !string.IsNullOrWhiteSpace(productId)
				? $"https://www.bom.gov.au/products/{productId}.shtml"
				: "https://www.bom.gov.au/warnings";
		}

		private static string ResolveBomSeverity(string title, string? capSeverity)
		{
			string titleLower = (title ?? "").ToLowerInvariant();
			if (titleLower.Contains("catastrophic")) return "catastrophic";

			if (!string.IsNullOrWhiteSpace(capSeverity))
			{
				string capLower = capSeverity.Trim().ToLowerInvariant();
				if (capLower is "extreme" or "severe" or "moderate" or "minor") return capLower;
			}

			if (titleLower.Contains("extreme")) return "extreme";
			if (titleLower.Contains("severe") || titleLower.Contains("major")) return "severe";
			if (titleLower.Contains("warning")) return "moderate";
			return "minor";
		}

		private static bool IsBomIgnoredTitle(string title) =>
			title.Contains("Cancellation", StringComparison.OrdinalIgnoreCase) ||
			title.Contains("Warning Summary", StringComparison.OrdinalIgnoreCase) ||
			title.Contains("No current warning", StringComparison.OrdinalIgnoreCase) ||
			title.Contains("No warnings currently", StringComparison.OrdinalIgnoreCase);

		private static (string Title, string RegionText) SplitBomTitleAndRegion(string rawTitle)
		{
			string cleaned = _multipleSpacesRegex.Replace(rawTitle.Replace("\n", " ").Replace("\r", " ").Replace('\xA0', ' '), " ").Trim();
			cleaned = _bomTitlePrefixRegex.Replace(cleaned, "").Trim();

			Match titleMatch = _titleForRegionRegex.Match(cleaned);
			if (titleMatch.Success)
			{
				return (titleMatch.Groups[1].Value.Trim(), "for " + titleMatch.Groups[2].Value.Trim() + "\n\n");
			}

			return (cleaned, "");
		}

		private static List<BomRawWarning> ParseBomCapWarnings(
			byte[] capBytes,
			string productId,
			string fallbackRawTitle,
			string fallbackTitle,
			string fallbackRegionText,
			string fallbackDesc,
			string fallbackLink,
			string fallbackPubDate,
			string? payloadColor,
			out bool isCancelled)
		{
			isCancelled = false;
			List<BomRawWarning> results = [];

			XmlDocument capDoc = LoadXmlSafe(capBytes);

			string msgType = capDoc.GetElementsByTagName("msgType", "*")[0]?.InnerText?.Trim() ?? "";
			string status = capDoc.GetElementsByTagName("status", "*")[0]?.InnerText?.Trim() ?? "";
			if (msgType.Equals("Cancel", StringComparison.OrdinalIgnoreCase) ||
				(!string.IsNullOrWhiteSpace(status) && !status.Equals("Actual", StringComparison.OrdinalIgnoreCase)))
			{
				isCancelled = true;
				return results;
			}

			string identifier = capDoc.GetElementsByTagName("identifier", "*")[0]?.InnerText?.Trim() ?? "";
			string sent = capDoc.GetElementsByTagName("sent", "*")[0]?.InnerText?.Trim() ?? fallbackPubDate;
			XmlNodeList infoNodes = capDoc.GetElementsByTagName("info", "*");

			for (int i = 0; i < infoNodes.Count; i++)
			{
				if (infoNodes[i] is not XmlElement infoEl) continue;

				string lang = infoEl.GetElementsByTagName("language", "*")[0]?.InnerText?.Trim() ?? "";
				if (!string.IsNullOrWhiteSpace(lang) && !lang.StartsWith("en", StringComparison.OrdinalIgnoreCase)) continue;

				string expiresRaw = infoEl.GetElementsByTagName("expires", "*")[0]?.InnerText?.Trim() ?? "";
				DateTimeOffset? expiresUtc = DateTimeOffset.TryParse(expiresRaw, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out DateTimeOffset parsedExp)
					? parsedExp.ToUniversalTime()
					: null;

				if (expiresUtc.HasValue && expiresUtc.Value < DateTimeOffset.UtcNow) continue;

				string headline = infoEl.GetElementsByTagName("headline", "*")[0]?.InnerText?.Trim() ?? "";
				string eventName = infoEl.GetElementsByTagName("event", "*")[0]?.InnerText?.Trim() ?? "";
				string capDesc = infoEl.GetElementsByTagName("description", "*")[0]?.InnerText?.Trim() ?? "";
				string instruction = infoEl.GetElementsByTagName("instruction", "*")[0]?.InnerText?.Trim() ?? "";
				string capSeverity = infoEl.GetElementsByTagName("severity", "*")[0]?.InnerText?.Trim() ?? "";
				string webLink = infoEl.GetElementsByTagName("web", "*")[0]?.InnerText?.Trim() ?? "";

				string effectiveRawTitle = !string.IsNullOrWhiteSpace(fallbackRawTitle) ? fallbackRawTitle : (!string.IsNullOrWhiteSpace(headline) ? headline : eventName);
				if (IsBomIgnoredTitle(effectiveRawTitle) || IsBomIgnoredTitle(headline)) continue;

				var (splitTitle, splitRegion) = SplitBomTitleAndRegion(!string.IsNullOrWhiteSpace(headline) ? headline : effectiveRawTitle);
				string title = !string.IsNullOrWhiteSpace(fallbackTitle) && fallbackTitle != "Unknown Warning"
					? fallbackTitle
					: (!string.IsNullOrWhiteSpace(splitTitle) ? splitTitle : (!string.IsNullOrWhiteSpace(eventName) ? eventName : "Weather Warning"));

				List<string> polygons = [];
				List<string> circles = [];
				List<string> geocodes = [];
				List<string> areaDescs = [];

				XmlNodeList areaNodes = infoEl.GetElementsByTagName("area", "*");
				for (int a = 0; a < areaNodes.Count; a++)
				{
					if (areaNodes[a] is not XmlElement areaEl) continue;

					string areaDesc = areaEl.GetElementsByTagName("areaDesc", "*")[0]?.InnerText?.Trim() ?? "";
					if (!string.IsNullOrWhiteSpace(areaDesc)) areaDescs.Add(areaDesc);

					XmlNodeList polyNodes = areaEl.GetElementsByTagName("polygon", "*");
					for (int p = 0; p < polyNodes.Count; p++)
					{
						string poly = polyNodes[p]?.InnerText?.Trim() ?? "";
						if (!string.IsNullOrWhiteSpace(poly)) polygons.Add(poly);
					}

					XmlNodeList circleNodes = areaEl.GetElementsByTagName("circle", "*");
					for (int c = 0; c < circleNodes.Count; c++)
					{
						string circ = circleNodes[c]?.InnerText?.Trim() ?? "";
						if (!string.IsNullOrWhiteSpace(circ)) circles.Add(circ);
					}

					XmlNodeList geoNodes = areaEl.GetElementsByTagName("geocode", "*");
					for (int g = 0; g < geoNodes.Count; g++)
					{
						if (geoNodes[g] is not XmlElement geoEl) continue;
						string geoVal = geoEl.GetElementsByTagName("value", "*")[0]?.InnerText?.Trim() ?? "";
						if (!string.IsNullOrWhiteSpace(geoVal) && !geocodes.Contains(geoVal, StringComparer.OrdinalIgnoreCase))
						{
							geocodes.Add(geoVal);
						}
					}
				}

				string detailedDesc = !string.IsNullOrWhiteSpace(capDesc) ? capDesc : fallbackDesc;
				if (!string.IsNullOrWhiteSpace(instruction) && !detailedDesc.Contains(instruction, StringComparison.OrdinalIgnoreCase))
				{
					detailedDesc = string.IsNullOrWhiteSpace(detailedDesc) ? instruction : $"{detailedDesc}\n\nAction: {instruction}";
				}

				string regionText = !string.IsNullOrWhiteSpace(fallbackRegionText) ? fallbackRegionText : splitRegion;
				if (string.IsNullOrWhiteSpace(regionText) && areaDescs.Count > 0)
				{
					string joinedAreas = string.Join(", ", areaDescs.Distinct(StringComparer.OrdinalIgnoreCase));
					if (!detailedDesc.Contains(joinedAreas, StringComparison.OrdinalIgnoreCase))
					{
						regionText = $"for {joinedAreas}\n\n";
					}
				}

				string severity = ResolveBomSeverity($"{title} {headline}", capSeverity);
				string expiresDisplay = expiresUtc.HasValue ? FormatExpirationDate(expiresRaw) : ExtractExpirationFromText(detailedDesc);
				string resolvedLink = NormalizeBomLink(!string.IsNullOrWhiteSpace(fallbackLink) ? fallbackLink : webLink, productId);
				string searchable = NormalizeAuSearchText($"{effectiveRawTitle} {headline} {regionText} {string.Join(" ", areaDescs)} {detailedDesc}");

				results.Add(new BomRawWarning(
					productId,
					identifier,
					i,
					title,
					regionText,
					detailedDesc,
					resolvedLink,
					sent,
					severity,
					payloadColor,
					expiresDisplay,
					expiresUtc,
					polygons,
					circles,
					geocodes,
					searchable));
			}

			return results;
		}

		private static (string? BodyText, List<string> Areas, DateTimeOffset? ExpiresUtc, string? ExpiresRaw, string? IssueTime, bool IsCancelled) ParseBomProductXml(byte[] xmlBytes, string title)
		{
			XmlDocument doc = LoadXmlSafe(xmlBytes);

			string status = doc.GetElementsByTagName("status", "*")[0]?.InnerText?.Trim() ?? "";
			if (status.Equals("C", StringComparison.OrdinalIgnoreCase) || status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
			{
				return (null, [], null, null, null, true);
			}

			string expiresRaw = doc.GetElementsByTagName("expiry-time", "*")[0]?.InnerText?.Trim() ?? "";
			DateTimeOffset? expiresUtc = DateTimeOffset.TryParse(expiresRaw, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out DateTimeOffset parsedExp)
				? parsedExp.ToUniversalTime()
				: null;

			if (expiresUtc.HasValue && expiresUtc.Value < DateTimeOffset.UtcNow)
			{
				return (null, [], expiresUtc, expiresRaw, null, true);
			}

			string? issueTime = doc.GetElementsByTagName("issue-time-utc", "*")[0]?.InnerText?.Trim();

			List<string> areas = [];
			XmlNodeList areaNodes = doc.GetElementsByTagName("area", "*");
			for (int i = 0; i < areaNodes.Count; i++)
			{
				string areaDesc = areaNodes[i]?.Attributes?["description"]?.Value?.Trim() ?? "";
				if (!string.IsNullOrWhiteSpace(areaDesc) && !areas.Contains(areaDesc, StringComparer.OrdinalIgnoreCase))
				{
					areas.Add(areaDesc);
				}
			}

			List<string> paragraphs = [];
			XmlNodeList textNodes = doc.GetElementsByTagName("text", "*");
			for (int i = 0; i < textNodes.Count; i++)
			{
				if (textNodes[i] is not XmlElement textEl) continue;

				string textType = textEl.GetAttribute("type");
				if (textType.Equals("warning_title", StringComparison.OrdinalIgnoreCase)) continue;

				XmlNodeList pNodes = textEl.GetElementsByTagName("p", "*");
				if (pNodes.Count > 0)
				{
					for (int p = 0; p < pNodes.Count; p++)
					{
						string pText = pNodes[p]?.InnerText?.Trim() ?? "";
						if (!string.IsNullOrWhiteSpace(pText) && !pText.Equals(title, StringComparison.OrdinalIgnoreCase))
						{
							paragraphs.Add(pText);
						}
					}
				}
				else
				{
					string t = textEl.InnerText?.Trim() ?? "";
					if (!string.IsNullOrWhiteSpace(t) && !t.Equals(title, StringComparison.OrdinalIgnoreCase))
					{
						paragraphs.Add(t);
					}
				}
			}

			string? bodyText = paragraphs.Count > 0 ? string.Join("\n\n", paragraphs.Distinct()) : null;
			return (bodyText, areas, expiresUtc, string.IsNullOrWhiteSpace(expiresRaw) ? null : expiresRaw, issueTime, false);
		}

		private static string CleanBomPlainText(byte[] txtBytes)
		{
			string text = Encoding.UTF8.GetString(txtBytes).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
			Match idMatch = _bomIdRegex.Match(text);
			if (idMatch.Success && idMatch.Index < 32)
			{
				text = text[(idMatch.Index + idMatch.Length)..].TrimStart();
			}
			return _multipleNewlinesRegex.Replace(text, "\n\n").Trim();
		}

		private static string GetBomPrecisFileName(string statePrefix) => statePrefix switch
		{
			"IDV" => "IDV10753.xml",
			"IDQ" => "IDQ11295.xml",
			"IDW" => "IDW14199.xml",
			"IDS" => "IDS10044.xml",
			"IDT" => "IDT16710.xml",
			"IDD" => "IDD10207.xml",
			_ => "IDN11060.xml"
		};

		private static Dictionary<string, (HashSet<string> Aacs, HashSet<string> DistrictNames)> ParseBomAreaHierarchy(byte[] precisXmlBytes)
		{
			Dictionary<string, (string Description, string Type, string ParentAac)> areasByAac = new(StringComparer.OrdinalIgnoreCase);

			using (MemoryStream ms = new(precisXmlBytes))
			{
				XmlReaderSettings settings = new()
				{
					DtdProcessing = DtdProcessing.Prohibit,
					XmlResolver = null
				};
				using XmlReader reader = XmlReader.Create(ms, settings);
				while (reader.Read())
				{
					if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "area")
					{
						string aac = reader.GetAttribute("aac")?.Trim() ?? "";
						string desc = reader.GetAttribute("description")?.Trim() ?? "";
						string type = reader.GetAttribute("type")?.Trim() ?? "";
						string parentAac = reader.GetAttribute("parent-aac")?.Trim() ?? "";
						if (!string.IsNullOrWhiteSpace(aac))
						{
							areasByAac[aac] = (desc, type, parentAac);
						}
					}
				}
			}

			Dictionary<string, (HashSet<string> Aacs, HashSet<string> DistrictNames)> lookup = new(StringComparer.OrdinalIgnoreCase);

			foreach (var kvp in areasByAac)
			{
				string aac = kvp.Key;
				var (desc, type, _) = kvp.Value;
				if (type.Equals("region", StringComparison.OrdinalIgnoreCase) || aac.Contains("_FA", StringComparison.OrdinalIgnoreCase)) continue;

				string cleanKey = CleanAuTerm(desc);
				if (string.IsNullOrWhiteSpace(cleanKey)) continue;

				if (!lookup.TryGetValue(cleanKey, out var entry))
				{
					entry = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
					lookup[cleanKey] = entry;
				}

				string currAac = aac;
				for (int depth = 0; depth < 5 && !string.IsNullOrWhiteSpace(currAac); depth++)
				{
					if (currAac.Contains("_FA", StringComparison.OrdinalIgnoreCase)) break;
					entry.Aacs.Add(currAac);

					if (!areasByAac.TryGetValue(currAac, out var curr)) break;
					if (curr.Type.Equals("region", StringComparison.OrdinalIgnoreCase)) break;

					string cleanCurr = CleanAuTerm(curr.Description);
					if (!string.IsNullOrWhiteSpace(cleanCurr)) entry.DistrictNames.Add(cleanCurr);

					currAac = curr.ParentAac;
				}
			}

			return lookup;
		}

		private static async Task<List<BomRawWarning>> GetOrFetchBomStateWarningsAsync(string statePrefix)
		{
			bool hasFreshWarnings = _bomStateFeedCache.TryGetValue(statePrefix, out var cached) &&
									(DateTime.UtcNow - cached.FetchedUtc) < _bomStateCacheTtl;
			bool hasFreshHierarchy = _bomHierarchyCache.TryGetValue(statePrefix, out var cachedHierarchy) &&
									 (DateTime.UtcNow - cachedHierarchy.FetchedUtc) < _bomHierarchyCacheTtl;

			if (hasFreshWarnings && hasFreshHierarchy)
			{
				return cached!.Warnings;
			}

			await _bomFtpThrottle.WaitAsync();
			try
			{
				hasFreshWarnings = _bomStateFeedCache.TryGetValue(statePrefix, out cached) &&
								   (DateTime.UtcNow - cached.FetchedUtc) < _bomStateCacheTtl;
				hasFreshHierarchy = _bomHierarchyCache.TryGetValue(statePrefix, out cachedHierarchy) &&
									(DateTime.UtcNow - cachedHierarchy.FetchedUtc) < _bomHierarchyCacheTtl;

				if (hasFreshWarnings && hasFreshHierarchy)
				{
					return cached!.Warnings;
				}

				using BomFtpClient ftp = new();
				await ftp.ConnectAndOpenDirectoryAsync(BomFtpDirectory);

				if (!hasFreshHierarchy)
				{
					string precisFile = GetBomPrecisFileName(statePrefix);
					try
					{
						byte[]? precisBytes = await ftp.DownloadBytesAsync(precisFile);
						if (precisBytes != null && precisBytes.Length > 0)
						{
							var hierarchy = ParseBomAreaHierarchy(precisBytes);
							_bomHierarchyCache[statePrefix] = new BomAreaHierarchyCacheEntry(DateTime.UtcNow, hierarchy);
							System.Diagnostics.Debug.WriteLine($"[AU ALERTS] Loaded {hierarchy.Count} BoM location-to-district mappings from {precisFile}.");
						}
					}
					catch (Exception ex)
					{
						System.Diagnostics.Debug.WriteLine($"[AU ALERTS] Precis hierarchy fetch failure ({precisFile}): {ex.Message}");
					}
				}

				if (hasFreshWarnings)
				{
					return cached!.Warnings;
				}

				List<BomRawWarning> fetched = [];
				List<string> capFiles = await ftp.ListFilesAsync($"{statePrefix}*.cap.xml");
				List<string> tsunamiFiles = await ftp.ListFilesAsync("IDY*_cap.xml");
				if (tsunamiFiles.Count > 0) capFiles.AddRange(tsunamiFiles);

				capFiles = [.. capFiles
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.Take(50)];

				System.Diagnostics.Debug.WriteLine($"[AU ALERTS] FTP listed {capFiles.Count} CAP files for prefix '{statePrefix}'.");

				int capFetchFailures = 0;
				Exception? lastCapException = null;

				foreach (string capFile in capFiles)
				{
					try
					{
						byte[]? capBytes = await ftp.DownloadBytesAsync(capFile);
						if (capBytes == null || capBytes.Length == 0) continue;

						Match pidMatch = _bomIdRegex.Match(capFile);
						string productId = pidMatch.Success ? pidMatch.Value.ToUpperInvariant() : Path.GetFileNameWithoutExtension(capFile);

						List<BomRawWarning> capWarnings = ParseBomCapWarnings(
							capBytes, productId, "", "Unknown Warning", "", "", "", "", null, out bool isCancelled);

						if (isCancelled || capWarnings.Count == 0) continue;

						// Enrich from companion product XML / TXT when CAP description is empty
						if (capWarnings.Any(w => string.IsNullOrWhiteSpace(w.Description)) && !string.IsNullOrWhiteSpace(productId))
						{
							string? bodyText = null;
							List<string> xmlAreas = [];
							try
							{
								byte[]? prodXmlBytes = await ftp.DownloadBytesAsync($"{productId}.product.xml")
									?? await ftp.DownloadBytesAsync($"{productId}.xml");

								if (prodXmlBytes != null && prodXmlBytes.Length > 0)
								{
									var (parsedBody, parsedAreas, _, _, _, parsedCancelled) = ParseBomProductXml(prodXmlBytes, capWarnings[0].Title);
									if (!parsedCancelled)
									{
										bodyText = parsedBody;
										xmlAreas = parsedAreas;
									}
								}
							}
							catch (Exception ex)
							{
								System.Diagnostics.Debug.WriteLine($"[AU ALERTS] Companion XML parse failure ({productId}): {ex.Message}");
							}

							if (string.IsNullOrWhiteSpace(bodyText))
							{
								try
								{
									byte[]? txtBytes = await ftp.DownloadBytesAsync($"{productId}.txt");
									if (txtBytes != null && txtBytes.Length > 0)
									{
										bodyText = CleanBomPlainText(txtBytes);
									}
								}
								catch (Exception ex)
								{
									System.Diagnostics.Debug.WriteLine($"[AU ALERTS] Companion TXT fetch failure ({productId}): {ex.Message}");
								}
							}

							if (!string.IsNullOrWhiteSpace(bodyText))
							{
								string extraSearch = NormalizeAuSearchText($"{string.Join(" ", xmlAreas)} {bodyText}");
								for (int i = 0; i < capWarnings.Count; i++)
								{
									if (string.IsNullOrWhiteSpace(capWarnings[i].Description))
									{
										capWarnings[i] = capWarnings[i] with
										{
											Description = bodyText,
											SearchableAreaText = $"{capWarnings[i].SearchableAreaText} {extraSearch}".Trim()
										};
									}
								}
							}
						}

						fetched.AddRange(capWarnings);
					}
					catch (Exception ex)
					{
						capFetchFailures++;
						lastCapException = ex;
						System.Diagnostics.Debug.WriteLine($"[AU ALERTS] CAP parse failure ({capFile}): {ex.Message}");
					}
				}

				if (capFiles.Count > 0 && capFetchFailures == capFiles.Count)
				{
					App.LogCrash(lastCapException ?? new IOException($"All {capFiles.Count} BoM CAP downloads failed for prefix '{statePrefix}'."), $"AlertService.GetOrFetchBomStateWarningsAsync Failure ({statePrefix})");
					return [];
				}

				System.Diagnostics.Debug.WriteLine($"[AU ALERTS] Parsed {fetched.Count} active warning blocks for prefix '{statePrefix}'.");
				_bomStateFeedCache[statePrefix] = new BomStateFeedCacheEntry(DateTime.UtcNow, fetched);
				return fetched;
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"[AU ALERTS] BOM Anonymous FTP Fetch Failed ({statePrefix}): {ex.Message}");
				App.LogCrash(ex, $"AlertService.GetOrFetchBomStateWarningsAsync Failure ({statePrefix})");
				return [];
			}
			finally
			{
				_bomFtpThrottle.Release();
			}
		}

		private static async Task<List<WeatherAlert>> GetAustraliaAlertsAsync(double lat, double lon, string cityName, HashSet<string> dismissedAlerts, int alertFilterLevel)
		{
			List<WeatherAlert> alerts = [];
			var geo = await GetReverseGeocodeAsync(lat.ToString(System.Globalization.CultureInfo.InvariantCulture), lon.ToString(System.Globalization.CultureInfo.InvariantCulture));
			string rawState = (geo?.State ?? "").ToLowerInvariant();
			string statePrefix = rawState switch
			{
				var s when s.Contains("victoria") || s.Split('|').Contains("vic") => "IDV",
				var s when s.Contains("queensland") || s.Split('|').Contains("qld") => "IDQ",
				var s when s.Contains("western australia") || s.Split('|').Contains("wa") => "IDW",
				var s when s.Contains("south australia") || s.Split('|').Contains("sa") => "IDS",
				var s when s.Contains("tasmania") || s.Split('|').Contains("tas") => "IDT",
				var s when s.Contains("northern territory") || s.Split('|').Contains("nt") => "IDD",
				_ => "IDN" // Covers NSW, ACT, and acts as fallback
			};

			List<string> rawTokens = [CleanAuTerm(geo?.City), CleanAuTerm(cityName)];
			if (!string.IsNullOrWhiteSpace(geo?.State))
			{
				foreach (string part in geo.Value.State.Split('|', StringSplitOptions.RemoveEmptyEntries))
				{
					rawTokens.Add(CleanAuTerm(part));
				}
			}

			HashSet<string> tokenSet = new(
				rawTokens
					.Where(s => !string.IsNullOrWhiteSpace(s))
					.SelectMany(s => s.Split('/', StringSplitOptions.RemoveEmptyEntries))
					.Select(s => s.Trim())
					.Where(s => !string.IsNullOrWhiteSpace(s)),
				StringComparer.OrdinalIgnoreCase);

			List<BomRawWarning> stateWarnings = await GetOrFetchBomStateWarningsAsync(statePrefix);

			HashSet<string> matchAacs = new(StringComparer.OrdinalIgnoreCase);
			if (_bomHierarchyCache.TryGetValue(statePrefix, out var hierarchyEntry))
			{
				foreach (string token in tokenSet.ToArray())
				{
					if (hierarchyEntry.LookupByName.TryGetValue(token, out var resolved))
					{
						foreach (string aac in resolved.Aacs) matchAacs.Add(aac);
						foreach (string districtName in resolved.DistrictNames) tokenSet.Add(districtName);
					}
				}
			}

			string[] matchTokens = [.. tokenSet];
			System.Diagnostics.Debug.WriteLine($"[AU ALERTS] Matching {cityName} ({lat}, {lon}) -> Prefix '{statePrefix}', AACs: [{string.Join(", ", matchAacs)}], Tokens: {string.Join(", ", matchTokens.Select(t => $"'{t}'"))}");

			DateTimeOffset nowUtc = DateTimeOffset.UtcNow;

			foreach (BomRawWarning w in stateWarnings)
			{
				if (w.ExpiresUtc.HasValue && w.ExpiresUtc.Value <= nowUtc) continue;
				if (GetSeverityLevel(w.Severity) < alertFilterLevel) continue;

				bool hasGeometry = w.Polygons.Count > 0 || w.Circles.Count > 0;
				if (hasGeometry)
				{
					bool inside = w.Polygons.Any(poly => IsPointInOrNearPolygon(lat, lon, poly)) ||
								  w.Circles.Any(circle => IsPointInCircle(lat, lon, circle));
					if (!inside)
					{
						System.Diagnostics.Debug.WriteLine($"[AU ALERTS] SKIPPING '{w.ProductId} {w.Title}' (Outside {w.Polygons.Count} polygons / {w.Circles.Count} circles)");
						continue;
					}
				}
				else if (matchTokens.Length > 0 || matchAacs.Count > 0)
				{
					bool geocodeMatch = matchAacs.Count > 0 && w.Geocodes.Any(g => matchAacs.Contains(g));
					bool tokenMatch = matchTokens.Length > 0 && matchTokens.Any(token => Regex.IsMatch(w.SearchableAreaText, $@"\b{Regex.Escape(token)}\b"));
					if (!geocodeMatch && !tokenMatch)
					{
						System.Diagnostics.Debug.WriteLine($"[AU ALERTS] SKIPPING '{w.ProductId} {w.Title}' (No geometry; Geocodes=[{string.Join(", ", w.Geocodes)}], Areas='{w.RegionText.Trim()}')");
						continue;
					}
				}

				string alertId;
				if (!string.IsNullOrWhiteSpace(w.Identifier))
				{
					alertId = w.InfoIndex == 0
						? $"BOM_{w.Identifier}".Replace(" ", "_")
						: $"BOM_{w.Identifier}_{w.InfoIndex}".Replace(" ", "_");
				}
				else
				{
					int textHash = 0;
					foreach (char c in w.Description) textHash = unchecked(textHash * 31 + c);
					string idPrefix = !string.IsNullOrWhiteSpace(w.ProductId) ? w.ProductId : w.Title;
					alertId = $"BOM_{idPrefix}_{w.PubDate}_{textHash}".Replace(" ", "_");
				}

				if ((dismissedAlerts != null && dismissedAlerts.Contains(alertId)) || alerts.Any(a => a.Id == alertId)) continue;

				System.Diagnostics.Debug.WriteLine($"[AU ALERTS] MATCHED '{w.ProductId} {w.Title}' (Severity: {w.Severity}, Geometry: {hasGeometry})");

				alerts.Add(new WeatherAlert
				{
					Id = alertId,
					Event = CapitalizeFirst(w.Title),
					Sender = "Bureau of Meteorology",
					Description = w.RegionText + FormatAlertDescription(w.Description) + (string.IsNullOrWhiteSpace(w.Link) ? "" : $"\n\nMore info: {w.Link}") + $"\n\nExpires: {w.ExpiresDisplay}",
					SeverityColor = GetColorForSeverity(w.Severity, w.PayloadColor),
					SeverityLevel = GetSeverityLevel(w.Severity),
					ExpiresUtc = w.ExpiresUtc
				});
			}

			return alerts;
		}

		private static async Task<List<WeatherAlert>> GetCanadaAlertsAsync(double lat, double lon, HashSet<string> dismissedAlerts, int alertFilterLevel)
		{
			List<WeatherAlert> alerts = [];
			string bbox = $"{(lon - 0.2).ToString(System.Globalization.CultureInfo.InvariantCulture)},{(lat - 0.2).ToString(System.Globalization.CultureInfo.InvariantCulture)},{(lon + 0.2).ToString(System.Globalization.CultureInfo.InvariantCulture)},{(lat + 0.2).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
			string gcUrl = $"https://api.weather.gc.ca/collections/weather-alerts/items?lang=en&bbox={bbox}";
			using HttpResponseMessage response = await SendWithRetryAsync(() =>
			{
				HttpRequestMessage req = new(HttpMethod.Get, gcUrl);
				req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
				req.Headers.TryAddWithoutValidation("Accept", "application/geo+json");
				return req;
			});

			if (!response.IsSuccessStatusCode) return alerts;

			string json = await response.Content.ReadAsStringAsync();
			using JsonDocument doc = JsonDocument.Parse(json);
			if (doc.RootElement.TryGetProperty("features", out JsonElement features) && features.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement feature in features.EnumerateArray())
				{
					if (feature.TryGetProperty("geometry", out JsonElement geom) && !IsPointInGeoJsonGeometry(lat, lon, geom))
						continue;

					if (feature.TryGetProperty("properties", out JsonElement props))
					{
						string title = props.TryGetProperty("headline", out var h) && h.ValueKind == JsonValueKind.String ? h.GetString() ?? "Unknown Warning" :
									   props.TryGetProperty("headline_en", out var he) && he.ValueKind == JsonValueKind.String ? he.GetString() ?? "Unknown Warning" :
									   props.TryGetProperty("alert_name_en", out var an) && an.ValueKind == JsonValueKind.String ? an.GetString() ?? "Unknown Warning" : "Unknown Warning";

						string status = props.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() ?? "" :
										props.TryGetProperty("status_en", out var ste) && ste.ValueKind == JsonValueKind.String ? ste.GetString() ?? "" : "";

						if (status.Contains("ended", StringComparison.OrdinalIgnoreCase) || status.Contains("cancelled", StringComparison.OrdinalIgnoreCase)) continue;

						string description = props.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() ?? "No description provided." :
											 props.TryGetProperty("description_en", out var de) && de.ValueKind == JsonValueKind.String ? de.GetString() ?? "No description provided." :
											 props.TryGetProperty("alert_text_en", out var ate) && ate.ValueKind == JsonValueKind.String ? ate.GetString() ?? "No description provided." : "No description provided.";

						string pubDate = props.TryGetProperty("onset", out var on) && on.ValueKind == JsonValueKind.String ? on.GetString() ?? "" :
										 props.TryGetProperty("publication_datetime", out var pd) && pd.ValueKind == JsonValueKind.String ? pd.GetString() ?? "" : "";

						string alertId = $"GC_{title}_{pubDate}".Replace(" ", "_");

						if ((dismissedAlerts != null && dismissedAlerts.Contains(alertId)) || alerts.Any(a => a.Id == alertId)) continue;

						string impact = props.TryGetProperty("severity", out var imp) && imp.ValueKind == JsonValueKind.String ? imp.GetString() ?? "minor" :
										props.TryGetProperty("impact_en", out var impe) && impe.ValueKind == JsonValueKind.String ? impe.GetString() ?? "minor" : "minor";

						if (GetSeverityLevel(impact) < alertFilterLevel) continue;

						string? payloadColor = props.TryGetProperty("color", out var cProp) && cProp.ValueKind == JsonValueKind.String ? cProp.GetString() : null;
						if (string.IsNullOrWhiteSpace(payloadColor))
							payloadColor = props.TryGetProperty("alert_color", out var acProp) && acProp.ValueKind == JsonValueKind.String ? acProp.GetString() : null;

						string exp = props.TryGetProperty("expiration_datetime", out var expDt) && expDt.ValueKind != JsonValueKind.Null ? expDt.GetString() ?? "" : props.TryGetProperty("event_end_datetime", out var evEndDt) && evEndDt.ValueKind != JsonValueKind.Null ? evEndDt.GetString() ?? "" : "";
						DateTimeOffset? expiresUtc = TryParseExpirationUtc(exp);
						if (expiresUtc.HasValue && expiresUtc.Value <= DateTimeOffset.UtcNow) continue;

						alerts.Add(new WeatherAlert
						{
							Id = alertId,
							Event = CapitalizeFirst(title),
							Sender = "Environment Canada",
							Description = FormatAlertDescription(description) + $"\n\nExpires: {FormatExpirationDate(exp)}",
							SeverityColor = GetColorForSeverity(impact, payloadColor),
							SeverityLevel = GetSeverityLevel(impact),
							ExpiresUtc = expiresUtc
						});
					}
				}
			}
			return alerts;
		}

		private static string CapitalizeFirst(string text)
		{
			if (string.IsNullOrWhiteSpace(text)) return text ?? "";
			return char.ToUpperInvariant(text[0]) + text[1..];
		}

		private static string FormatAlertDescription(string? description)
		{
			if (string.IsNullOrWhiteSpace(description)) return "No description provided.";
			string[] paragraphs = _paragraphSplitRegex.Split(description.Replace("\r\n", "\n"));
			for (int i = 0; i < paragraphs.Length; i++)
			{
				paragraphs[i] = _whitespaceCleanupRegex.Replace(paragraphs[i].Replace("\n", " "), " ").Trim();
			}
			return string.Join("\n\n", paragraphs);
		}

		private static DateTimeOffset? TryParseExpirationUtc(string? rawDate)
		{
			if (string.IsNullOrWhiteSpace(rawDate) || rawDate == "NoExp" || rawDate == "0" || rawDate == "Undetermined")
				return null;

			return DateTimeOffset.TryParse(
				rawDate,
				System.Globalization.CultureInfo.InvariantCulture,
				System.Globalization.DateTimeStyles.RoundtripKind,
				out DateTimeOffset parsed)
				? parsed.ToUniversalTime()
				: null;
		}

		private static string FormatExpirationDate(string? isoDate)
		{
			if (string.IsNullOrWhiteSpace(isoDate) || isoDate == "NoExp" || isoDate == "0") return "Undetermined";
			if (DateTime.TryParse(isoDate, out DateTime dt)) return dt.ToString("MMM d, h:mm tt");
			return "Undetermined";
		}

		private static string ExtractExpirationFromText(string text)
		{
			if (string.IsNullOrWhiteSpace(text)) return "Undetermined";
			var match = _expirationExtractionRegex.Match(text);
			if (match.Success)
			{
				string extracted = match.Groups[1].Value.Trim();
				return extracted.Length > 35 ? "Undetermined" : extracted;
			}
			return "Undetermined";
		}

		private static int GetSeverityLevel(string apiSeverityString)
		{
			if (string.IsNullOrEmpty(apiSeverityString)) return 1;
			return apiSeverityString.ToLower() switch
			{
				"catastrophic" => 5,
				"extreme" => 4,
				"severe" => 3,
				"moderate" => 2,
				"minor" => 1,
				"advisory" => 1,
				_ => 1
			};
		}

		private static Color GetColorForSeverity(string severity, string? payloadColor = null)
		{
			if (!string.IsNullOrWhiteSpace(payloadColor))
			{
				try
				{
					var obj = ColorConverter.ConvertFromString(payloadColor);
					if (obj is Color c) return c;
				}
				catch { }
			}

			return severity.ToLower() switch
			{
				"catastrophic" => Color.FromRgb(255, 0, 255), // Fuchsia / Magenta
				"extreme" => Color.FromRgb(220, 53, 69),
				"severe" => Color.FromRgb(253, 126, 20),
				"moderate" => Color.FromRgb(255, 193, 7),
				"minor" => Color.FromRgb(23, 162, 184),
				"advisory" => Color.FromRgb(23, 162, 184),
				_ => Color.FromRgb(108, 117, 125)
			};
		}

		private static readonly char[] _geoSplitChars = [' ', '\n', '\r'];

		private static bool IsPointInGeoJsonGeometry(double lat, double lon, JsonElement geom)
		{
			if (geom.ValueKind != JsonValueKind.Object || !geom.TryGetProperty("type", out JsonElement typeProp)) return true;
			string type = typeProp.GetString() ?? "";
			if (!geom.TryGetProperty("coordinates", out JsonElement coords) || coords.ValueKind != JsonValueKind.Array) return true;

			if (type.Equals("Polygon", StringComparison.OrdinalIgnoreCase))
			{
				return IsPointInGeoJsonPolygon(lat, lon, coords);
			}
			else if (type.Equals("MultiPolygon", StringComparison.OrdinalIgnoreCase))
			{
				foreach (JsonElement poly in coords.EnumerateArray())
				{
					if (IsPointInGeoJsonPolygon(lat, lon, poly)) return true;
				}
				return false;
			}
			return true;
		}

		private static bool IsPointInGeoJsonPolygon(double lat, double lon, JsonElement polyCoords)
		{
			if (polyCoords.ValueKind != JsonValueKind.Array || polyCoords.GetArrayLength() == 0) return false;
			JsonElement outerRing = polyCoords[0];
			if (outerRing.ValueKind != JsonValueKind.Array) return false;

			List<(double Lat, double Lon)> poly = [];
			foreach (JsonElement pt in outerRing.EnumerateArray())
			{
				if (pt.ValueKind == JsonValueKind.Array && pt.GetArrayLength() >= 2 &&
					pt[0].TryGetDouble(out double pLon) && pt[1].TryGetDouble(out double pLat))
				{
					poly.Add((pLat, pLon));
				}
			}

			if (poly.Count < 3) return false;

			bool isInside = false;
			int j = poly.Count - 1;
			for (int i = 0; i < poly.Count; i++)
			{
				double xi = poly[i].Lon, yi = poly[i].Lat;
				double xj = poly[j].Lon, yj = poly[j].Lat;

				bool intersect = ((yi > lat) != (yj > lat)) && (lon < (xj - xi) * (lat - yi) / (yj - yi) + xi);
				if (intersect) isInside = !isInside;

				j = i;
			}
			return isInside;
		}

		private static bool IsPointInOrNearPolygon(double lat, double lon, string? polygonString, double maxEdgeDistanceDeg = 0.05)
		{
			if (IsPointInPolygon(lat, lon, polygonString)) return true;
			if (string.IsNullOrWhiteSpace(polygonString) || maxEdgeDistanceDeg <= 0) return false;

			string[] points = polygonString.Split(_geoSplitChars, StringSplitOptions.RemoveEmptyEntries);
			if (points.Length < 3) return false;

			List<(double Lat, double Lon)> poly = [];
			foreach (string point in points)
			{
				string[] coords = point.Split(',');
				if (coords.Length == 2 &&
					double.TryParse(coords[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pLat) &&
					double.TryParse(coords[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pLon))
				{
					poly.Add((pLat, pLon));
				}
			}

			if (poly.Count < 3) return false;

			double maxDistSq = maxEdgeDistanceDeg * maxEdgeDistanceDeg;
			int j = poly.Count - 1;
			for (int i = 0; i < poly.Count; i++)
			{
				double xi = poly[i].Lon, yi = poly[i].Lat;
				double xj = poly[j].Lon, yj = poly[j].Lat;
				double dx = xj - xi;
				double dy = yj - yi;
				double lenSq = dx * dx + dy * dy;
				double t = lenSq > 0 ? Math.Clamp(((lon - xi) * dx + (lat - yi) * dy) / lenSq, 0.0, 1.0) : 0.0;
				double projX = xi + t * dx;
				double projY = yi + t * dy;
				double distSq = (lon - projX) * (lon - projX) + (lat - projY) * (lat - projY);
				if (distSq <= maxDistSq) return true;
				j = i;
			}

			return false;
		}

		private static bool IsPointInPolygon(double lat, double lon, string? polygonString)
		{
			if (string.IsNullOrWhiteSpace(polygonString)) return false;

			string[] points = polygonString.Split(_geoSplitChars, StringSplitOptions.RemoveEmptyEntries);
			if (points.Length < 3) return false;

			List<(double Lat, double Lon)> poly = [];
			foreach (string point in points)
			{
				string[] coords = point.Split(',');
				if (coords.Length == 2 &&
					double.TryParse(coords[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pLat) &&
					double.TryParse(coords[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pLon))
				{
					poly.Add((pLat, pLon));
				}
			}

			if (poly.Count < 3) return false;

			bool isInside = false;
			int j = poly.Count - 1;
			for (int i = 0; i < poly.Count; i++)
			{
				double xi = poly[i].Lon, yi = poly[i].Lat;
				double xj = poly[j].Lon, yj = poly[j].Lat;

				bool intersect = ((yi > lat) != (yj > lat)) && (lon < (xj - xi) * (lat - yi) / (yj - yi) + xi);
				if (intersect) isInside = !isInside;

				j = i;
			}
			return isInside;
		}

		private static bool IsPointInCircle(double lat, double lon, string? circleString)
		{
			if (string.IsNullOrWhiteSpace(circleString)) return false;

			string[] parts = circleString.Split(_geoSplitChars, StringSplitOptions.RemoveEmptyEntries);
			if (parts.Length == 2)
			{
				string[] coords = parts[0].Split(',');
				if (coords.Length == 2 &&
					double.TryParse(coords[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double cLat) &&
					double.TryParse(coords[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double cLon) &&
					double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double radiusKm))
				{
					double R = 6371; // Earth radius in km
					double dLat = (lat - cLat) * Math.PI / 180.0;
					double dLon = (lon - cLon) * Math.PI / 180.0;
					double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(cLat * Math.PI / 180.0) * Math.Cos(lat * Math.PI / 180.0) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
					double c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
					return (R * c) <= radiusKm;
				}
			}
			return false;
		}

		private static async Task<List<WeatherAlert>> GetNewZealandAlertsAsync(double lat, double lon, HashSet<string> dismissedAlerts, int alertFilterLevel)
		{
			List<WeatherAlert> alerts = [];
			string nzUrl = "https://alerts.metservice.com/cap/rss";

			try
			{
				using HttpResponseMessage response = await SendWithRetryAsync(() =>
				{
					HttpRequestMessage req = new(HttpMethod.Get, nzUrl);
					req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
					req.Headers.TryAddWithoutValidation("Accept", "application/rss+xml, application/xml, text/xml");
					return req;
				});
				if (!response.IsSuccessStatusCode) return alerts;

				using System.IO.Stream xmlStream = await response.Content.ReadAsStreamAsync();
				System.Xml.XmlDocument xmlDoc = new();
				xmlDoc.Load(xmlStream);

				System.Xml.XmlNodeList? items = xmlDoc.GetElementsByTagName("item");

				if (items != null)
				{
					foreach (System.Xml.XmlNode item in items)
					{
						string title = item.SelectSingleNode("title")?.InnerText ?? "Unknown Warning";
						string link = item.SelectSingleNode("link")?.InnerText ?? "";
						string pubDate = item.SelectSingleNode("pubDate")?.InnerText ?? "";

						string alertId = $"NZMET_{title}_{pubDate}".Replace(" ", "_");

						if ((dismissedAlerts != null && dismissedAlerts.Contains(alertId)) || alerts.Any(a => a.Id == alertId)) continue;

						string severity = "minor";
						string titleLower = title.ToLower();

						if (titleLower.Contains("red")) severity = "extreme";
						else if (titleLower.Contains("orange")) severity = "severe";
						else if (titleLower.Contains("watch")) severity = "moderate";

						if (GetSeverityLevel(severity) < alertFilterLevel) continue;

						string? payloadColor = item.SelectSingleNode("color")?.InnerText;

						string detailedDesc = item.SelectSingleNode("description")?.InnerText ?? "No description provided.";
						string expiresTime = "Undetermined";
						bool affectsLocation = false;

						if (!string.IsNullOrWhiteSpace(link))
						{
							try
							{
								using var pageResponse = await SendWithRetryAsync(() =>
								{
									HttpRequestMessage req = new(HttpMethod.Get, link);
									req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
									return req;
								}, maxAttempts: 2, attemptTimeoutSeconds: 15);

								if (pageResponse.IsSuccessStatusCode)
								{
									string capXml = await pageResponse.Content.ReadAsStringAsync();
									System.Xml.XmlDocument capDoc = new();
									capDoc.LoadXml(capXml);

									var polygons = capDoc.GetElementsByTagName("polygon", "*");
									for (int i = 0; i < polygons.Count; i++)
									{
										if (IsPointInPolygon(lat, lon, polygons[i]?.InnerText))
										{
											affectsLocation = true;
											break;
										}
									}

									if (!affectsLocation)
									{
										var circles = capDoc.GetElementsByTagName("circle", "*");
										for (int i = 0; i < circles.Count; i++)
										{
											if (IsPointInCircle(lat, lon, circles[i]?.InnerText))
											{
												affectsLocation = true;
												break;
											}
										}
									}

									var descs = capDoc.GetElementsByTagName("description", "*");
									if (descs.Count > 0) detailedDesc = descs[0]?.InnerText ?? detailedDesc;

									var instructions = capDoc.GetElementsByTagName("instruction", "*");
									if (instructions.Count > 0 && !string.IsNullOrWhiteSpace(instructions[0]?.InnerText))
									{
										detailedDesc += "\n\nAction: " + instructions[0]!.InnerText;
									}

									var expiresList = capDoc.GetElementsByTagName("expires", "*");
									if (expiresList.Count > 0) expiresTime = expiresList[0]?.InnerText ?? "Undetermined";
								}
							}
							catch (Exception ex)
							{
								System.Diagnostics.Debug.WriteLine($"MetService live fetch failure: {ex.Message}");
								App.LogCrash(ex, "AlertService.GetNewZealandAlertsAsync Live Fetch Failure");
							}
						}

						if (!affectsLocation) continue;

						DateTimeOffset? expiresUtc = TryParseExpirationUtc(expiresTime);
						if (expiresUtc.HasValue && expiresUtc.Value <= DateTimeOffset.UtcNow) continue;

						alerts.Add(new WeatherAlert
						{
							Id = alertId,
							Event = CapitalizeFirst(title),
							Sender = "MetService New Zealand",
							Description = FormatAlertDescription(detailedDesc) + (string.IsNullOrWhiteSpace(link) ? "" : $"\n\nMore info: {link}") + $"\n\nExpires: {FormatExpirationDate(expiresTime)}",
							SeverityColor = GetColorForSeverity(severity, payloadColor),
							SeverityLevel = GetSeverityLevel(severity),
							ExpiresUtc = expiresUtc
						});
					}
				}
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"MetService Alert Error: {ex.Message}");
				App.LogCrash(ex, "AlertService.GetNewZealandAlertsAsync Failure");
			}

			return alerts;
		}
	}
}