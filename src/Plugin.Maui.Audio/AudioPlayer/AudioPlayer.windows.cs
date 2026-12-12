using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;
using static Microsoft.Maui.ApplicationModel.Permissions;

namespace Plugin.Maui.Audio;

partial class AudioPlayer : IAudioPlayer
{
	bool isDisposed = false;
	readonly MediaPlayer player;
	AudioPlayerOptions? audioPlayerOptions;
	MediaSource? fileSource;

	public double CurrentPosition => player.PlaybackSession.Position.TotalSeconds;

	public double Duration => player.PlaybackSession.NaturalDuration.TotalSeconds;

	public double Volume
	{
		get => player.Volume;
		set => SetVolume(value, Balance);
	}

	public double Balance
	{
		get => player.AudioBalance;
		set => SetVolume(Volume, value);
	}

	public double Speed
	{
		get => player.PlaybackSession.PlaybackRate;
		set => SetSpeedInternal(value);
	}

	protected void SetSpeedInternal(double speed)
	{
		player.PlaybackSession.PlaybackRate = Math.Clamp(speed, MinimumSpeed, MaximumSpeed);
	}

	public double MinimumSpeed => 0;

	public double MaximumSpeed => 8;

	public bool CanSetSpeed => true;

	public bool IsPlaying => player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing; //might need to expand

	public bool Loop
	{
		get => player.IsLoopingEnabled;
		set => player.IsLoopingEnabled = value;
	}

	public bool CanSeek => player.PlaybackSession.CanSeek;

	public static Windows.Storage.Streams.IRandomAccessStream ConvertToRandomAccessStream(MemoryStream memoryStream)
	{
		var randomAccessStream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
		using (var outputStream = randomAccessStream.GetOutputStreamAt(0))
		{
			using (var dataWriter = new Windows.Storage.Streams.DataWriter(outputStream))
			{
				dataWriter.WriteBytes(memoryStream.ToArray());
				dataWriter.StoreAsync().AsTask().GetAwaiter().GetResult();
			}
		}
		return randomAccessStream;
	}

	public AudioPlayer(AudioPlayerOptions audioPlayerOptions)
		: this(CreatePlayer(), audioPlayerOptions)
	{
		SetPreferredOutputDevice(audioPlayerOptions.PreferredOutputDeviceName);
	}

	AudioPlayer(MediaPlayer player, AudioPlayerOptions audioPlayerOptions)
	{
		this.player = player;
		this.audioPlayerOptions = audioPlayerOptions;

		if (player is null)
		{
			throw new FailedToLoadAudioException($"Failed to create {nameof(MediaPlayer)} instance. Reason unknown.");
		}

		player.MediaFailed += OnError;
		player.MediaEnded += OnPlaybackEnded;
		Speed = 1.0;
	}

	void OnError(MediaPlayer sender, MediaPlayerFailedEventArgs e)
	{
		OnError(new MediaPlayerFailedEventArgsWrapper(e));
	}

	public void SetSource(Stream audioStream)
	{
		if (audioStream is System.IO.MemoryStream memoryStream)
		{
			var winStream = ConvertToRandomAccessStream(memoryStream);
			player.Source = MediaSource.CreateFromStream(winStream, string.Empty);
		}
		else
		{
			player.Source = MediaSource.CreateFromStream(audioStream?.AsRandomAccessStream(), string.Empty);
		}

		fileSource?.Dispose();
		fileSource = null;

		// Reapply preferred output device after source change for consistency
		SetPreferredOutputDevice(audioPlayerOptions?.PreferredOutputDeviceName);
	}

	public AudioPlayer(Stream audioStream, AudioPlayerOptions audioPlayerOptions)
	{
		player = CreatePlayer();
		this.audioPlayerOptions = audioPlayerOptions;

		if (player is null)
		{
			throw new FailedToLoadAudioException($"Failed to create {nameof(MediaPlayer)} instance. Reason unknown.");
		}

		player.MediaFailed += OnError;

		if (audioStream is System.IO.MemoryStream memoryStream)
		{
			var winStream = ConvertToRandomAccessStream(memoryStream);
			player.Source = MediaSource.CreateFromStream(winStream, string.Empty);
		}
		else
		{
			player.Source = MediaSource.CreateFromStream(audioStream?.AsRandomAccessStream(), string.Empty);
		}


		player.MediaEnded += OnPlaybackEnded;
		Speed = 1.0;

		SetPreferredOutputDevice(audioPlayerOptions.PreferredOutputDeviceName);
	}

	public AudioPlayer(string fileName, AudioPlayerOptions audioPlayerOptions)
	{
		player = CreatePlayer();
		this.audioPlayerOptions = audioPlayerOptions;

		if (player is null)
		{
			throw new FailedToLoadAudioException($"Failed to create {nameof(MediaPlayer)} instance. Reason unknown.");
		}

		player.Source = MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/" + fileName));
		player.MediaEnded += OnPlaybackEnded;
		Speed = 1.0;

		SetPreferredOutputDevice(audioPlayerOptions.PreferredOutputDeviceName);
	}

	internal static async Task<IAudioPlayer> CreateFromFileAsync(string filePath, AudioPlayerOptions options)
	{
		var file = await StorageFile.GetFileFromPathAsync(filePath).AsTask().ConfigureAwait(false);
		var audioPlayer = new AudioPlayer(CreatePlayer(), options);

		try
		{
			await audioPlayer.SetPreferredOutputDeviceAsync(options.PreferredOutputDeviceName).ConfigureAwait(false);
			audioPlayer.fileSource = MediaSource.CreateFromStorageFile(file);
			await audioPlayer.OpenSourceAsync(audioPlayer.fileSource).ConfigureAwait(false);
			return audioPlayer;
		}
		catch
		{
			audioPlayer.Dispose();
			throw;
		}
	}

	async Task OpenSourceAsync(MediaSource source)
	{
		var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

		void OnOpened(MediaPlayer sender, object args) => opened.TrySetResult();
		void OnOpenFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
			opened.TrySetException(new FailedToLoadAudioException($"Could not open the audio file: {args.ErrorMessage}"));

		player.MediaOpened += OnOpened;
		player.MediaFailed += OnOpenFailed;
		try
		{
			player.Source = source;
			await opened.Task.ConfigureAwait(false);
		}
		finally
		{
			player.MediaOpened -= OnOpened;
			player.MediaFailed -= OnOpenFailed;
		}
	}

	void OnPlaybackEnded(MediaPlayer sender, object args)
	{
		if (isDisposed)
		{
			return;
		}

		PlaybackEnded?.Invoke(sender, EventArgs.Empty);
	}

	public void Play()
	{
		if (player.Source is null)
		{
			return;
		}

		if (player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing)
		{
			Pause();
			Seek(0);
		}

		player.Play();
	}

	public void Pause()
	{
		player.Pause();
	}

	public void Stop()
	{
		Stop(true);
	}

	void Stop(bool raisePlaybackEnded)
	{
		Pause();
		Seek(0);

		if (raisePlaybackEnded)
		{
			OnPlaybackEnded(player, EventArgs.Empty);
		}
	}

	public void Seek(double position)
	{
		if (player.PlaybackSession is null)
		{
			return;
		}

		try
		{
			if (player.PlaybackSession.CanSeek)
			{
				player.PlaybackSession.Position = TimeSpan.FromSeconds(position);
			}
		}
		catch (Exception e)
		{
			Console.WriteLine(e);
		}
	}

	void SetVolume(double volume, double balance)
	{
		if (isDisposed)
		{
			return;
		}

		player.Volume = Math.Clamp(volume, 0, 1);
		player.AudioBalance = Math.Clamp(balance, -1, 1);
	}

	static MediaPlayer CreatePlayer()
	{
		return new MediaPlayer() { AutoPlay = false, IsLoopingEnabled = false };
	}

	void SetPreferredOutputDevice(string? preferredDeviceName)
		=> SetPreferredOutputDeviceAsync(preferredDeviceName).GetAwaiter().GetResult();

	async Task SetPreferredOutputDeviceAsync(string? preferredDeviceName)
	{
		if (string.IsNullOrWhiteSpace(preferredDeviceName))
		{
			return;
		}

		try
		{
			var devices = await Windows.Devices.Enumeration.DeviceInformation
				.FindAllAsync(Windows.Media.Devices.MediaDevice.GetAudioRenderSelector())
				.AsTask()
				.ConfigureAwait(false);

			var targetDevice = devices.FirstOrDefault(d =>
				d.Name.Contains(preferredDeviceName, StringComparison.OrdinalIgnoreCase));

			if (targetDevice is not null)
			{
				player.AudioDevice = targetDevice;
			}
			else
			{
				System.Diagnostics.Trace.TraceWarning($"Requested audio output device '{preferredDeviceName}' not found.");
			}
		}
		catch (Exception ex)
		{
			System.Diagnostics.Trace.TraceError($"Error setting preferred audio output device: {ex.Message}");
		}
	}

	protected virtual void Dispose(bool disposing)
	{
		if (isDisposed)
		{
			return;
		}

		isDisposed = true;

		if (disposing)
		{
			using var source = fileSource;
			fileSource = null;

			player.MediaFailed -= OnError;
			player.MediaEnded -= OnPlaybackEnded;

			try
			{
				if (player.PlaybackSession.CanPause)
				{
					Stop(false);
				}
			}
			finally
			{
				player.Dispose();
			}
		}
	}
}

public class MediaPlayerFailedEventArgsWrapper : EventArgs
{
	public MediaPlayerFailedEventArgs Error { get; }

	public int ErrorCode { get; }
	public string ErrorMessage { get; }

	public MediaPlayerFailedEventArgsWrapper(MediaPlayerFailedEventArgs args)
	{
		Error = args ?? throw new ArgumentNullException(nameof(args));
		ErrorCode = (int)args.Error;
		ErrorMessage = args.Error.ToString();
	}
}
