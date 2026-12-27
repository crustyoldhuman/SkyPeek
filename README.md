# <p align="center">Welcome to SkyPeek!</p>
<br>
<p align="center"><img height="380" alt="SkyPeek Promotional Poster Art" src="https://github.com/user-attachments/assets/d7f48193-8269-4e90-905e-b60c21ed5159" /></p>

<div align="center">
<h4>Take a peek into your weather.</h4></div>

## Introduction

Thanks for checking out SkyPeek! I believe weather is basically a human right, and as a species we deserve an easy way to check it (since our taxes pay for it anyway) without wading through clickbait news feeds, stalkerish telemetry, subscriptions, or MSN Weather ads.

So I made SkyPeek—a free, open-source Windows 10/11 weather app that puts live temperature right in your taskbar system tray by the clock. If you're looking for a clean alternative to the Windows 11 Weather Widget with live radar, per-city severe weather alerts, 24-hour and 10-day forecasts, air quality, and native Windows theme integration—all with no accounts, sign-ups, or API keys—give SkyPeek a chance.

<p align="center"><img width="400" alt="AdTrackingFreePromo" src="https://github.com/user-attachments/assets/48858a94-a481-484e-aef6-75306d3d1d3c" /> <img width="400" alt="AdTrackingFreePromo" src="https://github.com/user-attachments/assets/a4a7b67e-6290-4b81-bf8c-0b7183a557c6" /></p>

<div align="center">

## Table of Contents

1\. [System Requirements](#system-requirements)<br>
2\. [Installation & Removal](#installation--removal)<br>
3\. [Quick-Start Guide](#quick-start-guide)<br>
4\. [Navigation & Usage](#navigation--usage)<br>
5\. [Current Tab](#current-tab)<br>
6\. [Hourly Tab](#hourly-tab)<br>
7\. [Daily Tab](#daily-tab)<br>
8\. [Location Management](#location-management)<br>
9\. [Weather Alerts](#weather-alerts)<br>
10\. [Daily Summary](#daily-summary)<br>
11\. [Live Radar](#live-radar)<br>
12\. [Tray Menu](#tray-menu)<br>
13\. [Settings](#settings)<br>
14\. [Third Party Services Info](#third-party-services-info)<br>
15\. [Accessibility Information](#accessibility-information)<br>
16\. [Updates & Support](#updates--support)<br>
17\. [Privacy Policy](#privacy-policy)<br>
18\. [User License](#user-license)<br>
19\. [Third-Party Open-Source Licenses](#third-party-open-source-licenses)<br>
20\. [Shameless Plugs](#shameless-plugs)

</div>
    
## System Requirements

- Windows 10 Version 2004 (May 2020 Update) OR Windows 11
- 64-bit system architecture
- Processor (CPU): Multi-core processor with at least 1.0 GHz clock speed
- Memory (RAM): at least 4GB
- Graphics (GPU): A DirectX-compatible GPU with at least 256MB of VRAM is highly recommended. SkyPeek is heavily optimized, but it does feature (disable-able) animated vector graphics that may tax lower end machines.
- ~212MB of hard drive space
- Mouse or Keyboard: SkyPeek is WCAG 2.0 compliant and includes a custom keyboard navigation engine that fully supports all features, as well as traditional mouse controls. 
- Internet Connection: An active connection is strictly required to fetch live meteorological data, interactive radar tile layers, and active weather alerts.
- Sound output (like a connected speaker) if you want to hear the audible alerts.

## Installation & Removal

### Installation

<p align="left"><a href="https://apps.microsoft.com/detail/9pk6cb35bsgd?referrer=appbadge&mode=full" target="_blank"  rel="noopener noreferrer">
	<img src="https://get.microsoft.com/images/en-us%20dark.svg" width="250"/>
</a></p>

#### Manual Installation via GitHub Releases:
1. Visit the <a href="https://github.com/crustyoldhuman/SkyPeek/releases">Releases</a> page and download the `SkyPeek_(version)_Setup.exe` file for the most recent release.
2. Run the downloaded setup file, and follow the directions on screen. 
3. Verify the default installation path, or select your own from the "Browse" button. Press "Next" to continue.
4. Verify installation procedures, and then click "Install".
5. Once the installer completes the operation, SkyPeek is installed and ready to go. Click "Finish" to launch the program.

### Removal
1. Open your Windows Settings -> Installed Apps
2. Find or search for SkyPeek in the Installed Apps list
3. Click the 3 dots on the SkyPeek app for its options list
4. Click "Uninstall" to remove SkyPeek from your system

## Quick-Start Guide
<p align="center"><img width="500" alt="TrayIconPromo" src="https://github.com/user-attachments/assets/d29fd285-4ad1-42b6-a20b-c2798db338dc" /></p>

1. SkyPeek will load your home location from either Windows Location Services or your network's IP address on first boot. 
2. To open the main weather window, left-click on SkyPeek's tray icon. You can navigate the tab views at the bottom by clicking, scrolling, or using the keyboard. 
3. To manually add a location, left-click the SkyPeek tray icon once and in the Current tab click the location at the top (defaults to Chicago, Illinois). Left-click "Location Manager" in this list. 
4. In the Location Manager, enter the location into the entry fields and click "Add location" to add it to your location list.
5. Left-click the tray icon to bring up your home location's weather info at any time. Right-click the tray icon for additional options & settings.

## Navigation & Usage

- SkyPeek can be fully navigated using keyboard controls or mouse controls.
- To use keyboard navigation, press an arrow key when a SkyPeek window is in focus. Then use the arrow keys to move the selection indicator around and press "Enter" to choose your selection. "Backspace" will take you back.
- To summon the pop-up weather window with a hotkey, you must go to SkyPeek Settings -> Behavior to enable this feature and setup your hotkey. 
- To access the tray icon menu without a mouse, press "Win + B" on your keyboard and then navigate with the arrows to the SkyPeek tray icon. You can then press "Shift + F10" to open the right click menu, or "Enter" to open the weather window. 
- Left-click the tray icon to bring up your home location's weather info at any time. Right-click the tray icon for additional options & settings. 
- SkyPeek fully supports all mouse navigation features and utilizes the scroll wheel and click-and-drag operations intuitively. For more specific mouse control interactions, please read the additional sections below. 

## Current Tab
<p align="center"><img width="500" alt="CurrentWeatherPromo" src="https://github.com/user-attachments/assets/492459cb-0923-4e0b-869a-f80e0294f16c" /></p>

- The Current tab is the default Home tab for the SkyPeek weather window. It displays the current weather information for your "Home" location.
- To view the current status of another location, click the current location at the top of the Current tab page and select one of your added locations. To add locations, select "Location Manager" at the bottom of the drop-down menu.
- Clicking the Radar button on the top-right corner of the Current tab will bring you to the Radar View (see [Live Radar](#live-radar)).
- When one of your added locations receives an active weather alert or warning, an alert icon will appear to the left of the current status. Click this icon to view your alerts. See [Weather Alerts](#weather-alerts) for more alert details.
- Clicking the current status weather icon above the temperature will bring you to the current location's Daily Summary. See [Daily Summary](#daily-summary) for additional details.
- The current temperature is displayed large and front-and-center with the "Feels like" temperature conveniently floating to its side on the left.
- If you hover your mouse over the current weather status text (i.e., "Overcast") the tooltip pop-up will display the last time the weather information was refreshed.
- The precipitation values for the Current information automatically transitions between forecasted precipitation amount and chance of precipitation. Similarly, the UV index and Air Quality values also automatically transition to keep the weather widget compact. 

## Hourly Tab
<p align="center"><img width="500" alt="CurrentWeatherPromo" src="https://github.com/user-attachments/assets/d08fe723-db9c-4fb0-bfb9-31d9325a6f07" /></p>

- The Hourly tab displays your current location's weather forecast organized in one-hour card blocks over the next 24-hour period. You can click on the scroll bar, use your scroll wheel on your mouse, or your keyboard controls to navigate through the hourly cards. 
- Like the Current Tab, the precipitation values on the hourly cards automatically transitions between the forecasted precipitation amount and the chance of precipitation. Similarly, the UV index and Air Quality values also automatically transition to keep the weather widget compact.
- You may notice the colored graph line plotted behind each hourly card. This is the hourly temperature graph and it is colored to indicate the intensity of the temperature for that hour. Higher temps are red, and cooler temps go through yellow, green, and then blue at the lowest temperatures. The y-axis represents the high and low temperatures for the full 24-hours so quickly scrolling through the hourly cards provides a rapid understanding of the day's temperature fluctuations. 
- The Hourly tab has two ways to present the 24-hour forecast: the graph view, and the agenda view. To swap between these two views, you can click the button on the top-right of the Hourly Tab to toggle between the two. Additionally, you can double-click anywhere on the hourly cards themselves to quickly toggle from agenda to graph and back again. 

## Daily Tab
<p align="center"><img width="500" alt="CurrentWeatherPromo" src="https://github.com/user-attachments/assets/4a07731f-6909-46f1-bc8c-bd5a581aaf59" /></p>

- The Daily tab provides you with a complete 10-day forecast for your current location. To navigate through the daily forecasts click on the scroll bar, use your mouse's scroll wheel, or use keyboard controls to navigate right and left through the cards. 
- Like the Current tab, the precipitation values on the daily cards automatically transitions between the forecasted precipitation amount and the chance of precipitation. Similarly, the UV index and Air Quality values also automatically transition to keep the weather widget compact.
- You may notice the Daily tab graph has two lines compared to the Hourly tab's single line. These two lines are colored to represent the high and low temperatures for the displayed day's forecast card. When you scroll through the cards you can use the color of the lines to get a rapid sense of how the daily temperatures will proceed for the future. 
- The Daily tab also presents its daily forecast in two ways: the graph view, and the agenda view. To swap between these two views, you can click the button on the top-right of page to toggle between the two. Additionally, you can double-click anywhere on the Daily cards themselves to quickly toggle from agenda to graph and back again. 

## Location Management
<p align="center"><img width="500" alt="CurrentWeatherPromo" src="https://github.com/user-attachments/assets/e9afca7a-a5a8-4653-a632-c8381af7dc2c" /></p>

- SkyPeek supports as many locations as it will take until it crashes (I added 10 at one point and it was fine). Do keep in mind some of the weather service APIs are not unlimited and if you add hundreds of locations and ask for their weather at once, you may get rate limited from the services themselves. 
- To manually add to or edit your existing location list you must first open your weather window and open the location drop down menu at the top from clicking on your Home location. Select "Location Manager" from this list. 
- Enter your Country, State/Province/etc., and city name in the fields provided and select your city name from the suggested locations that pop-up as you type.
- Click "Add location" under those fields, and see your new location get added to your list below.
- To remove a location, click the small red "x" on the location item in the list.
- To reorder your list, click and drag a location to the position you want and release the drag. 
- Alert options are available per-individual location. For more info, see [Weather Alerts](#weather-alerts) below. 

## Weather Alerts
<p align="center"><img width="500" src="https://github.com/user-attachments/assets/cd201213-cec1-4173-aa52-c9fa88bcb2d8" /></p>

- To enable or disable alerts or adjust program settings for how alerts behave and sound, see the Alerts Settings in [Settings](#settings).
- SkyPeek has a robust, customizable alert system that supports 5 countries: USA, Canada, UK, Australia, and New Zealand. 
- To customize alerts on a per-location basis, go to the Location Manager page from your location drop down menu in the Current tab and toggle the bell icon "on" to enable audible alerts for that location. 
- The triangle alert icon next to the bell cycles through the severity alert levels that you'll receive for each location. A toast notification will appear when adjusting the alert severity levels for a location to clarify your changes.
- When enabled in Settings, audible alert tones will be sounded once per location, even if that location receives multiple new alerts. 
- When an alert is received the Current view will display a pulsing triangular alert icon in the top left corner which you can click on to transition to the Active Alerts page. Alternatively, there is a "View Alerts" shortcut in the right click menu on the tray icon for quick access.
- The Active Alerts page displays a feed of every currently active alert for every location you've added in Location Manager. The Alert feed will automatically scroll to the location you're viewing in the Current tab. 
- Alerts are organized from top to down by severity level. When multiple locations have active alerts, the location groups are presented in the same order that they are set in your Location Manager. 
- A "New:" counter is shown to the right of the "Active Alerts" header text when there are alerts you have not seen yet. If you click on this counter text, the alert feed below will automatically scroll to the next unread alert. 
- To mark alerts as "read" you simply need to visually view them once in the Active Alerts page and they will automatically get marked as read. 
- To permanently clear an alert from the feed, click the "Clear alert" that appears below the alert text that you want to clear.
- To permanently clear ALL alerts in one go, scroll to the very bottom of the Active Alerts page and click the "Clear All Alerts" button.
- **TIP:** The alert text for each alert is highlightable, so you can copy/paste any important information and share it with your friends or family easily. 

## Daily Summary

- To access the daily summary, click on the large weather icon above the current temperature display in the Current tab. 
- Here, the entire day's weather is summarized for your selected location in paragraph form with bolded weather values — including a friendly sunscreen reminder, if you'll need it.
- Beneath the summary paragraph you can find the day's Moon phase as well. Make sure your water and crystals are good and charged. 
- Below that is a table for the day's Air Quality report. Here you can find both primary and secondary air pollutants and their severity ratings for the day for your selected location. 
- Like the Alerts page, the text here supports highlighting and copying so you can easily share your daily summary with friends or family. 

## Live Radar
<p align="center"><img width="500" alt="CurrentWeatherPromo" src="https://github.com/user-attachments/assets/6ac45bd1-ac7b-4576-8b82-4f30de72c436" /></p>

- The Live Radar page displays your currently selected location and its surrounding area's radar map, along with playback controls.
- Additionally, export buttons are provided so you can share your location's radar with friends or family. You can either copy the current radar frame to your clipboard to paste anywhere you want, or save the whole radar loop as an animated GIF. 
- **Note:** Exported radar images exclude your specific location dot on all radar images for anonymity. 

## Tray Menu

- Displays the current temperature of your Home location. Appears colored to indicate an active alert and its severity, provided the setting is enabled in the Settings window (see [Settings](#settings)).
- Right-click the tray icon to open the tray menu. Settings will spawn the Settings window, where you can configure SkyPeek to your liking. An option to "View alerts" will become enabled when an alert is active and opens the Active Alerts page directly. "Exit SkyPeek" shuts down the application.
- Left-clicking the tray icon will spawn the weather window. This is where you view all current and forecasted weather information. 
- To interact with the tray icon using only the keyboard, press "Win + B" and then navigate with the arrows to the SkyPeek tray icon. You can then press "Enter" to open the weather window or "Shift + F10" to open the right click menu.
- Hover your mouse cursor over the tray icon to bring up the tooltip with a brief summary of your current conditions.

## Settings
<p align="center"><img width="500" alt="CurrentWeatherPromo" src="https://github.com/user-attachments/assets/dfa327c4-c840-4871-8f3f-33838e4c11f7" /></p>

The Settings window is organized into 5 tabbed groups that contain settings related to each category. To apply any changes, press the "Save & close" button at the bottom of the window. To reject all changes and go back to the settings you had before changing anything, simply close the window using the "X" button in the navigation bar at the top-right of the window. 

- **Alerts**: You can enable/disable the alert system entirely, or customize your alert sounds that play when an alert comes in. When "Enable home alert colors for system tray" is enabled, the tray icon temperature will match the color of any active alert your home location is experiencing. 
- **Appearance**: SkyPeek has a number of theming options so you can make sure it fits in just right with your Windows vibe. You can select between a light and dark theme or set whether you want SkyPeek to apply your Windows theme accent color to its backgrounds and borders. The setting to "Use animated weather icons" is available here. Disabling this option will replace the animated weather icons with alternative static versions. The "Scale weather window" feature allows you to resize the main weather window to your liking. This ensures it will be your ideal size independently of screen resolution or DPI settings. Adjusting the slider provides a live preview of the window for perfect adjustment. 
- **Behavior**: To enable the SkyPeek weather pop-up at anytime without requiring interaction with the tray icon, enable the checkbox here and configure your keyboard shortcut to summon the weather window. The "Default tab view" setting lets you customize what you see when you first open the weather window. You can choose between the main three tabs or the Radar page. 
- **Units & time**: Customize the units SkyPeek uses to match your preference here. You can convert Fahrenheit to Celsius, mph to kph, inches to centimeters, point the wind arrow towards the wind source, and even switch to a 24-hour clock system. 
- **System**: Core system settings for SkyPeek. Set whether it starts on boot or whether or not it respects your Windows location here. Adjust the refresh interval for your weather information here from the default of 30 minutes. A 15 minute minimum is in place to balance real world data update frequency and to protect your IP from getting timed out from any of the services (especially if you have many locations added). You can export and import all of your SkyPeek locations and settings here by pressing the button. Just choose where to save the .JSON settings file. When you're ready to import your settings, just click the import settings button and load that .JSON file.

## Third Party Services Info

SkyPeek connects to various free, non-commercial weather and mapping services to provide all of its features without any account creation or API key requirements. Truly — SkyPeek *would not exist* without these providers. Here is a list of all services used and what they are for:

- **Open-Meteo**: Supplies current conditions, hourly and 10-day forecasts, air quality/pollen data, and forward geocoding (city name to coordinates). SkyPeek derives human-readable daily summaries, unified AQI/UV labels, and applies light precipitation/thunderstorm sanity guardrails to raw WMO codes.
  - *Attribution*: Weather data provided by [Open-Meteo](https://open-meteo.com) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) (non-commercial use).
- **BigDataCloud API**: Fallback reverse geocoding used on initial setup only if Windows Location Services is disabled or unavailable, determining your approximate city from your client IP address.
  - *Attribution*: Reverse geocoding powered by [BigDataCloud](https://www.bigdatacloud.com).
- **Nominatim (OpenStreetMap)**: Translates geo-coordinates into readable city, state, and sub-region names (cached locally and rate-limited). Needed to resolve GPS coordinates and match region-based alert feeds.
  - *Attribution*: Map data © OpenStreetMap contributors. Data is available under the [Open Database License](https://www.openstreetmap.org/copyright).
- **NWS Active Alerts API**: Live alert and warning provider for United States locations, provided by the [National Weather Service](https://www.weather.gov).
  - *Public domain data (U.S. Government work).*
- **Environment Canada Alerts API**: Provides active weather alerts and hazards for Canadian locations.
  - *Attribution*: Contains information licensed under the [Open Government Licence – Canada](https://open.canada.ca/en/open-government-licence-canada).
- **UK Weather Warnings (Met Office via MeteoAlarm)**: Retrieves official UK Met Office CAP v1.2 severe weather warnings via [MeteoAlarm](https://www.meteoalarm.org), with automatic fallback to the public UK Met Office RSS feed.
  - *Attribution*: Warnings issued by the Met Office, provided via EUMETNET – MeteoAlarm ([www.meteoalarm.org](https://www.meteoalarm.org)) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), and Met Office public sector information licensed under the [Open Government Licence v3.0](https://www.nationalarchives.gov.uk/doc/open-government-licence/version/3/). Time delays between this application and the www.meteoalarm.org website are possible. For the most up-to-date awareness information as published by the participating National Meteorological and Hydrological Services, please refer to www.meteoalarm.org.
- **MetService CAP Alerts Feed**: Retrieves severe weather alerts, warnings, and watches for New Zealand ([https://www.metservice.com](https://www.metservice.com)).
  - *Attribution*: This product incorporates information made freely available by MetService. Despite this, MetService is not associated with, and does not endorse, SkyPeek or how this product uses MetService information.
- **BoM Hazard Feeds (Anonymous FTP)**: Retrieves active Australian CAP weather warnings and district location mappings directly from the Australian Bureau of Meteorology's public Anonymous FTP service (`ftp://ftp.bom.gov.au/anon/gen/fwo/`) for personal, non-commercial use.
  - *Attribution*: © Commonwealth of Australia, Bureau of Meteorology ([copyright](https://www.bom.gov.au/other/copyright.shtml) | [disclaimer](https://www.bom.gov.au/other/disclaimer.shtml)). The Bureau of Meteorology does not guarantee the availability of files on its anonymous FTP service and is not associated with or endorsing SkyPeek.
- **RainViewer API & Tilecache**: Provides precipitation data for the Live Radar overlay tiles and frame timestamps (non-commercial use).
  - *Attribution*: Weather radar data provided by [RainViewer](https://www.rainviewer.com).
- **OpenStreetMap Tiles**: Source of the base map tiles for the Live Radar map (cached locally on disk).
  - *Attribution*: Map data © OpenStreetMap contributors. Data is available under the [Open Database License](https://www.openstreetmap.org/copyright).
- **Google Connectivity Check (`clients3.google.com/generate_204`)**: Lightweight empty-response endpoint queried only when weather fetches fail or network interfaces change, used strictly to distinguish an offline internet connection from a weather API outage.
- **GitHub Releases API (`api.github.com`)**: Used only by unpackaged builds (installer and standalone portable versions) once on startup to check whether a newer SkyPeek release is available. Microsoft Store builds do not perform this check.

## Accessibility Information

- SkyPeek was created to meet or exceed Web Content Accessibility Guidelines (WCAG) Level AA standards.
- Accessibility features include custom keyboard navigation engine with clear visual focus indicators, annotated elements for screen reader support, a contrast-appropriate UI, and options for reduced motion when navigating SkyPeek interfaces.
- For more information, visit https://www.w3.org/WAI/standards-guidelines/wcag/

## Updates & Support

- Updates: If an update is released, you will receive a notification (if enabled in Windows) in your Windows notifications along with a download link, and a new  option in SkyPeek's right click menu will appear for the update as well. This only applies to SkyPeek users that installed the program via the .exe setup file or the standalone portable version of the program. The Windows App store comes with automatic updates and will not exhibit this update behavior.
- **Offline mode**: if your system goes offline, an "Offline" tag will get added to your tray icon tooltip. Your last downloaded weather models will be displayed until connection is restored. Restoring connection will trigger an update if the time offline exceeds your weather refresh interval. 
- **API Unreachable**: if the weather services go down or your connection gets rate limited and you're not getting refresh updates (are you using any other weather sites or programs that may share the same API?), an "API Unreachable" tag will be added to your tray icon tooltip. The last downloaded weather models will be displayed normally until connection to weather services has been restored. This will trigger an update if the disconnection time exceeds your refresh interval.
- **Stuttering navigation, or slow transitions?** Try disabling window transparency and the animated weather icons in Settings -> Appearance. 
- **In the event that SkyPeek becomes unresponsive**, disappears from the system tray, or any other strange behavior — right click the windows taskbar and click "Task Manager". Then, search for SkyPeek and right-click on it. Choose "End task". Reopen SkyPeek.
- **Contact info**: SkyPeek is a personal passion project and does not offer contact information for formal support. If you want to stalk the developer, you can find them playing games on Twitch or YouTube @crustyoldhuman
- For a genuine issue with the app (like if you've discovered an error log by your settings file) breaking or failing to do its weather duties properly, please submit an issue here on GitHub. NOTE: I will check here periodically but again, SkyPeek is not my fulltime job, but a passion project.
  - https://github.com/crustyoldhuman/SkyPeek/issues

## Privacy Policy

SkyPeek does not collect telemetry, analytics, or personal tracking data. All network requests go directly from your PC to the third-party weather, mapping, and alert services required for the app to function.

<details>
<summary>Click to expand the full Privacy Policy (Last Updated: December 14, 2026)</summary>

### Privacy Policy for SkyPeek by Kevin Stanislawski
*Last Updated: December 14, 2026*

**1. Data Collection and Usage**  
SkyPeek ("the Application") is a desktop utility designed to provide weather forecasts, radar maps, and active weather alerts. To provide accurate localized weather data, the Application requires access to your geographic location. On first boot, the Application determines your home location using Windows Location Services, falling back to your network's IP address only if Windows Location Services is unavailable or disabled.

**2. Network Access and Data Transmission**  
The Application requires an active internet connection to fetch live meteorological data, interactive radar tile layers, and active weather alerts. To fetch this data, the Application transmits your selected location's latitude and longitude coordinates directly to specific third-party meteorological and mapping APIs.

**3. Third-Party Services**  
The Application routes requests directly from your device to the following third-party services:
- **BigDataCloud API** is used as a fallback on first boot to determine your approximate city from your client IP address if Windows Location Services is unavailable or disabled.
- **Nominatim (OpenStreetMap)** is used to translate latitude and longitude coordinates into readable address, city, state, and sub-region names.
- **Open-Meteo** is used to retrieve current forecasts, hourly/daily data, air quality indices, and coordinate translations.
- **RainViewer API and OpenStreetMap** are used to retrieve precipitation radar tile caches and base map tiles for the live radar view.
- **Meteorological agencies (USA, Canada, New Zealand)** — National Weather Service, Environment Canada, and MetService New Zealand receive coordinate, bounding-box, or feed requests over HTTPS to fetch active hazard feeds.
- **MeteoAlarm & UK Met Office** — SkyPeek requests the country-level UK warning feed over HTTPS from MeteoAlarm (`feeds.meteoalarm.org`), with automatic fallback to the UK Met Office public RSS feed; no GPS coordinates are transmitted to either service.
- **Australian Bureau of Meteorology (Anonymous FTP)** — SkyPeek retrieves state-level warning files and district mappings from `ftp.bom.gov.au` over unencrypted anonymous FTP (port 21) using state prefixes and static anonymous credentials (`anonymous` / `skypeek@users.noreply.github.com`); no GPS coordinates or personal data are transmitted.
- **Google Connectivity Check (`clients3.google.com/generate_204`)** is queried only during connection diagnostics or network changes to determine whether the device is offline or a weather API is unreachable.
- **GitHub Releases API (`api.github.com`)** is queried once at startup in unpackaged builds (installer and standalone portable versions) to check for application updates. Microsoft Store builds do not contact GitHub.

**4. Data Storage and Retention**  
The developer of the Application, Kevin Stanislawski, does not independently collect, store, log, transmit, or sell your personal information, IP address, or location data. All network queries are executed directly from your machine to third-party providers using the `SkyPeek/1.1.4 (+https://github.com/crustyoldhuman/SkyPeek)` User-Agent. The following files are stored strictly locally on your device (in the MSIX package LocalFolder/LocalCacheFolder, the portable directory, or `%LocalAppData%\SkyPeek`) and are never uploaded automatically:
- **`SkyPeekSettings.json` (and `.bak` backup):** Stores your saved location list, preferences, alert states, and cached weather payloads.
- **`SkyPeek_ErrorLog.txt` (and rotated `.old.txt`):** Stores local crash and diagnostic logs (such as API status codes or unhandled exceptions) strictly for user-initiated troubleshooting.
- **`TileCache` folder:** Stores cached OpenStreetMap PNG base map tiles and expiration timestamps locally to reduce network traffic and comply with OpenStreetMap tile usage policies.

**5. System Permissions**  
The Application utilizes standard Windows API calls for rendering its interface and managing optional startup/hotkey features. It also relies on native Windows geolocation services to pinpoint your current coordinates when enabled. If you decline location access, the Application falls back to IP-based geocoding or manual location entry.

**6. Contact Information**  
If you have any questions or concerns about this privacy policy, please contact the developer via the GitHub repository (https://github.com/crustyoldhuman/SkyPeek) or at `crustyoldhuman (AT) protonmail.com`.

</details>

## User License

- **Copyright & Warranty Notice:** SkyPeek is Copyright © 2026 Kevin Stanislawski. This program comes with **ABSOLUTELY NO WARRANTY**; it is free software, and you are welcome to redistribute it under the conditions of the GNU General Public License v3.0 (or later).
- SkyPeek is distributed under the GNU General Public License (GPLv3). You are free to use, modify, and distribute the software, provided that any modified versions or derivative works are also open-source and licensed under the identical GPL terms.
- Full license text: https://www.gnu.org/licenses/gpl-3.0.en.html

## Third-Party Open-Source Licenses

SkyPeek bundles and incorporates the following open-source libraries:

<details>
<summary>Click to expand bundled open-source components and licenses</summary>

### MIT-Licensed Components
- **H.NotifyIcon.Wpf (v2.4.1)** — Copyright © HavenDV & contributors ([GitHub](https://github.com/HavenDV/H.NotifyIcon))
- **WPF UI (wpf-ui v4.3.0)** — Copyright © Leszek Pomianowski & WPF UI Contributors ([GitHub](https://github.com/lepoco/wpfui))
- **LottieSharp (v2.4.3)** — Copyright © LottieSharp Contributors ([GitHub](https://github.com/ascorbic/LottieSharp))
- **Microsoft.Extensions.Hosting (v11.0.1)** — Copyright © .NET Foundation and Contributors ([GitHub](https://github.com/dotnet/runtime))
- **lottie-web (v5.12.2, embedded in `SkyPeekReadMe.html`)** — Copyright © 2015 Hernan Torrisi / Airbnb ([GitHub](https://github.com/airbnb/lottie-web))

Licensed under the [MIT License](https://opensource.org/licenses/MIT).

### Apache-2.0 Licensed Components
- **Magick.NET-Q8-AnyCPU (v15.1.2)** — Copyright © Dirk Lemstra & ImageMagick Studio LLC ([GitHub](https://github.com/dlemstra/Magick.NET))

Licensed under the [Apache License, Version 2.0](https://www.apache.org/licenses/LICENSE-2.0). Full upstream license and NOTICE files are published in the [Magick.NET repository](https://github.com/dlemstra/Magick.NET/blob/main/License.txt).

</details>

## Shameless Plugs

<h3><p align="center">Gaming Streams</h3></p>
<p align="center">I stream games no one cares about to a tiny audience on Twitch & YouTube. If you like yammering people, weird games, and custom stream interactions, check me out:
<p align="center"><img width="125" alt="crustyoldhuman avatar" src="https://github.com/user-attachments/assets/e4de8e77-57ed-4a98-8f70-d2c7246ca553" /></p>

<p align="center">https://www.youtube.com/@crustyoldhuman</p>
<p align="center">https://www.twitch.tv/crustyoldhuman</p>

<h3><p align="center">ProperDim</h3></p>
<p align="center">A screen brightness management and automation utility I designed specifically for PCs running on HDTVs so you have better control over your brightness levels without messing with your TV's terrible settings menu. Works on regular monitors as well. Includes hotkeys, state recovery, and custom minimum brightness settings.

<p align="center"><img width="400" alt="ProperDim Banner" src="https://github.com/user-attachments/assets/bae3ad72-5907-4276-b488-631919e46f79" /></p>
<p align="center">GitHub page: https://github.com/crustyoldhuman/ProperDim</p>
<p align="center">Microsoft Store (automatic updates): https://apps.microsoft.com/detail/9p4lhj799hxm</p>

<h3><p align="center">ProperHush</h3>
<p align="center">ProperDim's friendly companion. A simple audio controller for taming late-night listening in one click. Calm booming bass with Night Mode or pull quiet dialogue forward with Voice Boost, and automate both in the schedule. (Requires Equalizer APO, bundled with installer)
<p align="center"><img width="400" src="https://github.com/user-attachments/assets/c1bc9e92-6fec-46f7-96d2-dcce73007053" /></p>
<p align="center">GitHub page: https://github.com/crustyoldhuman/ProperHush</p>
<p align="center">Microsoft Store: https://apps.microsoft.com/detail/9mzz3rf6pcsp</p>

<h3><p align="center">Rapt Media Player</h3></p>
<p align="center">Rapt is a zero-bloat, minimalist media player designed for dark-room viewing, featuring dynamic ambient edge-glow, a tasteful audio visualizer, custom draggable subtitles, and instant hardware upscaling. It's entirely local and privacy-respecting, and can be downloaded and ran offline, or you can bookmark the live github url below.

<p align="center"><img width="500" src="https://github.com/user-attachments/assets/bb1bef2d-ca66-4ca1-bfa8-d1f6df702090" /></p>
<p align="center">Try it right now in your browser, no installation required: https://crustyoldhuman.github.io/Rapt/RaptVideoPlayer.html</p>
<p align="center">GitHub page: https://github.com/crustyoldhuman/Rapt</p>
<p align="center">Microsoft Store (automatic updates): https://apps.microsoft.com/detail/9P074TF9RTJ2</p>

---
Thanks for checking out SkyPeek, I'm really proud of it. If you like it, please consider sharing it with a friend or on social media.<br>

*-Created with love by [crustyoldhuman](https://github.com/crustyoldhuman)*
