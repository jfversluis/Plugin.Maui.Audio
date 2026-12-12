using AVFoundation;
using Foundation;

namespace Plugin.Maui.Audio;

/// <summary>
/// Platform-specific implementation of the <see cref="IAudioPlayer"/> interface for macOS/iOS platforms.
/// </summary>
partial class AudioPlayer : IAudioPlayer
{
	AVAudioPlayer player;
	readonly AudioPlayerOptions audioPlayerOptions;
	bool isDisposed;
	// Monotonic tokens invalidate deferred callbacks; these are versions, not reference counts.
	int playerGeneration;
	int playbackGeneration;
	EventHandler<AVStatusEventArgs>? finishedPlayingHandler;
	NSObject? interruptionObserver;
	bool wasPlayingBeforeInterruption = false;
	bool hasSetPortOverride;

	// Ref-count for session-wide Speaker override so disposing one player
	// doesn't clear the override while another player still needs it.
	static int speakerOverrideRefCount;
	static readonly object portOverrideLock = new();

	/// <summary>
	/// Gets the current position of audio playback in seconds.
	/// </summary>
	public double CurrentPosition => player.CurrentTime;

	/// <summary>
	/// Gets the length of audio in seconds.
	/// </summary>
	public double Duration => player.Duration;

	/// <summary>
	/// Gets or sets the playback volume 0 to 1 where 0 is no-sound and 1 is full volume.
	/// </summary>
	public double Volume
	{
		get => player.Volume;
		set => player.Volume = (float)Math.Clamp(value, 0, 1);
	}

	/// <summary>
	/// Gets or sets the balance left/right: -1 is 100% left : 0% right, 1 is 100% right : 0% left, 0 is equal volume left/right.
	/// </summary>
	public double Balance
	{
		get => player.Pan;
		set => player.Pan = (float)Math.Clamp(value, -1, 1);
	}

	/// <summary>
	/// Gets or sets the playback speed where 1 is normal speed.
	/// </summary>
	public double Speed
	{
		get => player?.Rate ?? 0;
		set => SetSpeedInternal(value);
	}

	/// <summary>
	/// Internal implementation for setting the playback speed.
	/// </summary>
	/// <param name="sp">The requested speed value to set.</param>
	protected void SetSpeedInternal(double sp)
	{
		// Rate property supports values in the range of 0.5 for half-speed playback to 2.0 for double-speed playback.
		var speedValue = Math.Clamp((float)sp, 0.5f, 2.0f);

		if (float.IsNaN(speedValue))
		{
			speedValue = 1.0f;
		}

		player.Rate = speedValue;
	}

	/// <summary>
	/// Gets the minimum speed value that can be set for playback.
	/// </summary>
	public double MinimumSpeed => 0.5;

	/// <summary>
	/// Gets the maximum speed value that can be set for playback.
	/// </summary>
	public double MaximumSpeed => 2;

	/// <summary>
	/// Gets a value indicating whether the playback speed can be changed.
	/// </summary>
	public bool CanSetSpeed => true;

	/// <summary>
	/// Gets a value indicating whether the currently loaded audio file is playing.
	/// </summary>
	public bool IsPlaying => player.Playing;

	/// <summary>
	/// Gets or sets whether the player will continuously repeat the currently playing sound.
	/// </summary>
	public bool Loop
	{
		get => player.NumberOfLoops != 0;
		set => player.NumberOfLoops = value ? -1 : 0;
	}

	/// <summary>
	/// Gets a value indicating whether the position of the loaded audio file can be updated.
	/// </summary>
	public bool CanSeek => true;

	static NSData? emptySource;

	/// <summary>
	/// Gets whether disposing this player deactivates the shared audio session.
	/// </summary>
	internal bool EndsSessionOnDispose => audioPlayerOptions.SessionLifetime is not SessionLifetime.KeepSessionAlive;

	internal AudioPlayer(AudioPlayerOptions audioPlayerOptions)
	{
		if (emptySource is null)
		{
			byte[] empty = new byte[16];
			int sampleRate = 44100;
			var source = new RawAudioSource(empty, sampleRate, 1);
			emptySource = NSData.FromArray(source.Bytes);
		}

		player = AVAudioPlayer.FromData(emptySource)
				 ?? throw new FailedToLoadAudioException("Unable to create AVAudioPlayer from data.");

		this.audioPlayerOptions = audioPlayerOptions;

		PreparePlayer();
	}

	/// <summary>
	/// Sets the audio source to the specified stream.
	/// </summary>
	/// <param name="audioStream">The audio stream to use as the source.</param>
	/// <exception cref="FailedToLoadAudioException">Thrown when the audio stream cannot be loaded.</exception>
	public void SetSource(Stream audioStream)
	{
		if (player is not null)
		{
			Interlocked.Increment(ref playerGeneration);
			if (finishedPlayingHandler is not null)
			{
				player.FinishedPlaying -= finishedPlayingHandler;
			}
			player.DecoderError -= OnPlayerError;
			UnregisterFromAudioInterruptions();
			ActiveSessionHelper.FinishSession(audioPlayerOptions);
			player.Stop();
			player.CurrentTime = 0;
			player.Dispose();
		}

		var data = NSData.FromStream(audioStream)
				   ?? throw new FailedToLoadAudioException("Unable to convert audioStream to NSData.");
		player = AVAudioPlayer.FromData(data)
				 ?? throw new FailedToLoadAudioException("Unable to create AVAudioPlayer from data.");

		// Release previous port override claim only after new player is ready
		var hadOverride = hasSetPortOverride;
		hasSetPortOverride = false;

		PreparePlayer();

		// Release the old claim — PreparePlayer established a new one if it succeeded
		if (hadOverride)
		{
			lock (portOverrideLock)
			{
				speakerOverrideRefCount--;
				if (speakerOverrideRefCount <= 0 && !hasSetPortOverride)
				{
					speakerOverrideRefCount = 0;
					try
					{
						AVAudioSession.SharedInstance().OverrideOutputAudioPort(AVAudioSessionPortOverride.None, out _);
					}
					catch { }
				}
			}
		}
	}

	internal AudioPlayer(Stream audioStream, AudioPlayerOptions audioPlayerOptions)
	{
		var data = NSData.FromStream(audioStream)
		   ?? throw new FailedToLoadAudioException("Unable to convert audioStream to NSData.");
		player = AVAudioPlayer.FromData(data)
		   ?? throw new FailedToLoadAudioException("Unable to create AVAudioPlayer from data.");

		this.audioPlayerOptions = audioPlayerOptions;

		PreparePlayer();
	}

	internal AudioPlayer(string fileName, AudioPlayerOptions audioPlayerOptions)
	{
		player = AVAudioPlayer.FromUrl(NSUrl.FromFilename(fileName))
		   ?? throw new FailedToLoadAudioException("Unable to create AVAudioPlayer from url.");

		this.audioPlayerOptions = audioPlayerOptions;

		PreparePlayer();
	}

	/// <summary>
	/// Releases the unmanaged resources used by the <see cref="AudioPlayer"/> and optionally releases the managed resources.
	/// </summary>
	/// <param name="disposing">true to release both managed and unmanaged resources; false to release only unmanaged resources.</param>
	protected virtual void Dispose(bool disposing)
	{
		if (isDisposed)
		{
			return;
		}

		isDisposed = true;
		Interlocked.Increment(ref playerGeneration);

		if (disposing)
		{
			// If this player set the port override, decrement ref count
			// and only clear the override when no other player needs it
			if (hasSetPortOverride)
			{
				lock (portOverrideLock)
				{
					speakerOverrideRefCount--;
					if (speakerOverrideRefCount <= 0)
					{
						speakerOverrideRefCount = 0;
						try
						{
							AVAudioSession.SharedInstance().OverrideOutputAudioPort(AVAudioSessionPortOverride.None, out _);
						}
						catch
						{
							// Best effort cleanup
						}
					}
				}
			}

			UnregisterFromAudioInterruptions();
			ActiveSessionHelper.FinishSession(audioPlayerOptions);

			if (finishedPlayingHandler is not null)
			{
				player.FinishedPlaying -= finishedPlayingHandler;
			}
			player.DecoderError -= OnPlayerError;
			player.Stop();
			player.CurrentTime = 0;
			player.Dispose();
		}
	}

	/// <summary>
	/// Pause playback if playing (does not resume).
	/// </summary>
	public void Pause() => player.Pause();

	/// <summary>
	/// Begin playback or resume if paused.
	/// </summary>
	public void Play()
	{
		Interlocked.Increment(ref playbackGeneration);

		if (player.Playing)
		{
			player.Pause();
			player.CurrentTime = 0;
		}
		else if (CurrentPosition >= Duration)
		{
			player.CurrentTime = 0;
		}

		SubscribeToFinishedPlaying();
		if (!player.Play())
		{
			// AVAudioPlayer reports a failed start only through its return value.
			OnError(EventArgs.Empty);
		}
	}

	/// <summary>
	/// Set the current playback position (in seconds).
	/// </summary>
	/// <param name="position">The position in seconds.</param>
	public void Seek(double position) => player.CurrentTime = position;

	/// <summary>
	/// Stop playback and set the current position to the beginning.
	/// </summary>
	public void Stop()
	{
		Interlocked.Increment(ref playbackGeneration);
		player.Stop();
		Seek(0);
		PlaybackEnded?.Invoke(this, EventArgs.Empty);
	}

	bool PreparePlayer()
	{
		ActiveSessionHelper.InitializeSession(audioPlayerOptions);

		// Set preferred output port if specified
		SetPreferredOutputPort(audioPlayerOptions.PreferredOutputPort);

		Interlocked.Increment(ref playerGeneration);
		SubscribeToFinishedPlaying();
		player.DecoderError += OnPlayerError;

		// Subscribe to audio session interruptions
		RegisterForAudioInterruptions();

		player.EnableRate = true;
		player.PrepareToPlay();

		return true;
	}

	void SubscribeToFinishedPlaying()
	{
		if (finishedPlayingHandler is not null)
		{
			player.FinishedPlaying -= finishedPlayingHandler;
		}

		var preparedPlayer = player;
		var generation = Volatile.Read(ref playerGeneration);
		var preparedPlaybackGeneration = Volatile.Read(ref playbackGeneration);
		finishedPlayingHandler = (_, e) =>
			OnPlayerFinishedPlaying(preparedPlayer, generation, preparedPlaybackGeneration, e);
		player.FinishedPlaying += finishedPlayingHandler;
	}

	void SetPreferredOutputPort(AudioOutputPort preferredPort)
	{
		// Don't call OverrideOutputAudioPort for Default — it would undo
		// another player's Speaker override since this is session-wide.
		if (preferredPort == AudioOutputPort.Default)
		{
			return;
		}

		try
		{
			var audioSession = AVAudioSession.SharedInstance();

			// Speaker override requires PlayAndRecord category to take effect.
			// If the session is currently using Playback, upgrade it.
			if (audioSession.Category == AVAudioSession.CategoryPlayback)
			{
				var catError = audioSession.SetCategory(
					AVAudioSessionCategory.PlayAndRecord,
					audioPlayerOptions.Mode,
					audioPlayerOptions.CategoryOptions | AVAudioSessionCategoryOptions.DefaultToSpeaker);

				if (catError is not null)
				{
					System.Diagnostics.Trace.TraceWarning($"Failed to set PlayAndRecord category for speaker override: {catError.LocalizedDescription}");
				}
			}

			var portOverride = (AVAudioSessionPortOverride)preferredPort;

			// Increment before the call so concurrent Dispose sees a non-zero count
			lock (portOverrideLock)
			{
				speakerOverrideRefCount++;
			}

			var success = audioSession.OverrideOutputAudioPort(portOverride, out NSError? nsError);

			if (!success)
			{
				// Roll back the increment on failure
				lock (portOverrideLock)
				{
					speakerOverrideRefCount--;
				}
				System.Diagnostics.Trace.TraceWarning($"Failed to set preferred output port: {nsError?.LocalizedDescription ?? "Unknown error"}");
			}
			else
			{
				hasSetPortOverride = true;
			}
		}
		catch (Exception ex)
		{
			// Roll back on exception
			lock (portOverrideLock)
			{
				speakerOverrideRefCount--;
			}
			System.Diagnostics.Trace.TraceError($"Error setting preferred audio output port: {ex.Message}");
		}
	}

	void RegisterForAudioInterruptions()
	{
		// Only register if interruption handling is enabled
		if (audioPlayerOptions.HandleAudioInterruptions)
		{
			// Register for AVAudioSession interruption notifications
			interruptionObserver = NSNotificationCenter.DefaultCenter.AddObserver(
				AVAudioSession.InterruptionNotification,
				HandleAudioSessionInterruption);
		}
	}

	void UnregisterFromAudioInterruptions()
	{
		if (interruptionObserver is not null)
		{
			NSNotificationCenter.DefaultCenter.RemoveObserver(interruptionObserver);
			interruptionObserver = null;
		}
	}

	void HandleAudioSessionInterruption(NSNotification notification)
	{
		var interruptionType = GetInterruptionType(notification);

		if (interruptionType == AVAudioSessionInterruptionType.Began)
		{
			// Audio session was interrupted (phone call, alarm, etc.)
			if (player.Playing)
			{
				wasPlayingBeforeInterruption = true;
				player.Pause();
			}
		}
		else if (interruptionType == AVAudioSessionInterruptionType.Ended)
		{
			// Audio session interruption ended
			var interruptionOptions = GetInterruptionOptions(notification);

			// Check if we should resume playback
			if (interruptionOptions.HasFlag(AVAudioSessionInterruptionOptions.ShouldResume) && wasPlayingBeforeInterruption)
			{
				wasPlayingBeforeInterruption = false;
				Play();
			}
		}
	}

	/// <summary>
	/// Retrieves the interruption type from an AVAudioSession interruption notification.
	/// </summary>
	/// <param name="notification">The notification containing interruption information.</param>
	/// <returns>The interruption type, or Began if it cannot be determined (safer default).</returns>
	AVAudioSessionInterruptionType GetInterruptionType(NSNotification notification)
	{
		var typeValue = notification.UserInfo?["AVAudioSessionInterruptionTypeKey"] as NSNumber;
		// Default to Began if type cannot be determined - safer to assume interruption started
		return typeValue != null ? (AVAudioSessionInterruptionType)(int)typeValue : AVAudioSessionInterruptionType.Began;
	}

	/// <summary>
	/// Retrieves the interruption options from an AVAudioSession interruption notification.
	/// </summary>
	/// <param name="notification">The notification containing interruption information.</param>
	/// <returns>The interruption options, or 0 if none are specified.</returns>
	AVAudioSessionInterruptionOptions GetInterruptionOptions(NSNotification notification)
	{
		var optionsValue = notification.UserInfo?["AVAudioSessionInterruptionOptionKey"] as NSNumber;
		return optionsValue != null ? (AVAudioSessionInterruptionOptions)(int)optionsValue : 0;
	}

	void OnPlayerError(object? sender, AVErrorEventArgs e)
	{
		OnError(e);
	}

	void OnPlayerFinishedPlaying(
		AVAudioPlayer finishedPlayer,
		int generation,
		int completedPlaybackGeneration,
		AVStatusEventArgs e)
	{
		if (finishedPlayer.Playing)
		{
			return;
		}

		NSRunLoop.Main.BeginInvokeOnMainThread(() =>
		{
			if (!isDisposed &&
				generation == Volatile.Read(ref playerGeneration) &&
				completedPlaybackGeneration == Volatile.Read(ref playbackGeneration) &&
				ReferenceEquals(player, finishedPlayer))
			{
				PlaybackEnded?.Invoke(this, e);
			}
		});
	}
}