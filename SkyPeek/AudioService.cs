using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace SkyPeek
{
	[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.19041.0")]
	public static class AudioService
	{
		private static readonly SemaphoreSlim _alertAudioLock = new(1, 1);

		private static async Task EnsureEmbeddedToneExtractedAsync(string fileName, string targetPath)
		{
			if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 0) return;

			await Application.Current.Dispatcher.InvokeAsync(() =>
			{
				if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 0) return;

				var resourceInfo = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/{fileName}"));
				if (resourceInfo == null) return;

				string tempWritePath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
				try
				{
					using (var resourceStream = resourceInfo.Stream)
					using (var fileStream = File.Create(tempWritePath))
					{
						resourceStream.CopyTo(fileStream);
						fileStream.Flush(flushToDisk: true);
					}
					File.Move(tempWritePath, targetPath, overwrite: true);
				}
				finally
				{
					try
					{
						if (File.Exists(tempWritePath)) File.Delete(tempWritePath);
					}
					catch { }
				}
			});
		}

		public static Task PlayAlertToneAsync(string selectedAlertTone, double alertVolume, int playCount = 1, Func<bool>? shouldContinuePlaying = null)
		{
			return Task.Run(async () =>
			{
				await _alertAudioLock.WaitAsync().ConfigureAwait(false);
				try
				{
					string toneToResolve = string.IsNullOrWhiteSpace(selectedAlertTone) ? "alerttone.wav" : selectedAlertTone;
					string path = toneToResolve;

					if (!Path.IsPathRooted(toneToResolve))
					{
						string localPhysicalPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", toneToResolve);
						if (File.Exists(localPhysicalPath) && new FileInfo(localPhysicalPath).Length > 0)
						{
							path = localPhysicalPath;
						}
						else
						{
							string tempPath = Path.Combine(Path.GetTempPath(), toneToResolve);
							await EnsureEmbeddedToneExtractedAsync(toneToResolve, tempPath).ConfigureAwait(false);
							path = tempPath;
						}
					}

					if (!File.Exists(path) || new FileInfo(path).Length == 0)
					{
						string fallbackPhysical = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "alerttone.wav");
						if (File.Exists(fallbackPhysical) && new FileInfo(fallbackPhysical).Length > 0)
						{
							path = fallbackPhysical;
						}
						else
						{
							string fallbackTemp = Path.Combine(Path.GetTempPath(), "alerttone.wav");
							await EnsureEmbeddedToneExtractedAsync("alerttone.wav", fallbackTemp).ConfigureAwait(false);
							path = fallbackTemp;
						}
					}

					if (!File.Exists(path) || new FileInfo(path).Length == 0)
					{
						System.Diagnostics.Debug.WriteLine($"[AUDIO] Alert tone file missing or empty: '{path}'");
						App.LogDiagnostic("AudioService", $"Alert tone file missing or empty: '{path}'");
						return;
					}

					string resolvedFullPath = Path.GetFullPath(path);
					double clampedVolume = Math.Clamp(alertVolume, 0.0, 1.0) * 0.95;

					for (int i = 0; i < playCount; i++)
					{
						if (i > 0 && shouldContinuePlaying != null && !shouldContinuePlaying()) break;
						var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

						MediaSource? mediaSource = null;
						MediaPlayer? player = null;
						try
						{
							try
							{
								StorageFile storageFile = await StorageFile.GetFileFromPathAsync(resolvedFullPath).AsTask().ConfigureAwait(false);
								mediaSource = MediaSource.CreateFromStorageFile(storageFile);
							}
							catch
							{
								mediaSource = MediaSource.CreateFromUri(new Uri(resolvedFullPath, UriKind.Absolute));
							}

							player = new MediaPlayer
							{
								AudioCategory = MediaPlayerAudioCategory.SoundEffects,
								Volume = clampedVolume,
								AutoPlay = true
							};
							player.CommandManager.IsEnabled = false;

							player.MediaEnded += (_, _) => tcs.TrySetResult(true);
							player.MediaFailed += (_, args) =>
							{
								System.Diagnostics.Debug.WriteLine($"[AUDIO] MediaFailed ({args.Error}): {args.ErrorMessage}");
								if (args.ExtendedErrorCode != null)
								{
									App.LogCrash(args.ExtendedErrorCode, $"AudioService MediaFailed ({args.Error}: {args.ErrorMessage}) ({resolvedFullPath})");
								}
								else
								{
									App.LogDiagnostic("AudioService", $"MediaFailed ({args.Error}: {args.ErrorMessage}) for '{resolvedFullPath}'.");
								}
								tcs.TrySetResult(false);
							};

							player.Source = mediaSource;

							await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
						}
						catch (TimeoutException)
						{
							App.LogDiagnostic("AudioService", $"Playback timed out after 10s on '{resolvedFullPath}'.");
						}
						finally
						{
							if (player != null)
							{
								try { player.Pause(); } catch { }
								try { player.Source = null; } catch { }
								player.Dispose();
							}
							mediaSource?.Dispose();
						}
					}
				}
				catch (Exception ex)
				{
					System.Diagnostics.Debug.WriteLine($"AudioService playback exception: {ex.Message}");
					App.LogCrash(ex, "AudioService.PlayAlertToneAsync Failure");
				}
				finally
				{
					_alertAudioLock.Release();
				}
			});
		}
	}
}