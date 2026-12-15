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
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace SkyPeek
{
	internal static class ReadmeLauncher
	{
		private const string EmbeddedResourceName = "SkyPeek.SkyPeekReadMe.html";
		private const string FallbackGitHubUrl = "https://github.com/crustyoldhuman/SkyPeek/blob/main/SkyPeekReadMe.html";
		private static readonly System.Threading.Lock _extractLock = new();

		public static void Open()
		{
			try
			{
				string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0.0";
				string tempPath = Path.Combine(Path.GetTempPath(), $"SkyPeekReadMe_{version}.html");

				lock (_extractLock)
				{
					using Stream? resourceStream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedResourceName);
					if (resourceStream != null)
					{
						if (!File.Exists(tempPath) || new FileInfo(tempPath).Length != resourceStream.Length)
						{
							using FileStream fs = File.Create(tempPath);
							resourceStream.CopyTo(fs);
						}

						Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
						return;
					}
				}
			}
			catch (Exception ex)
			{
				App.LogCrash(ex, "ReadmeLauncher.Open Extraction Failure");
			}

			try
			{
				Process.Start(new ProcessStartInfo(FallbackGitHubUrl) { UseShellExecute = true });
			}
			catch { }
		}
	}
}