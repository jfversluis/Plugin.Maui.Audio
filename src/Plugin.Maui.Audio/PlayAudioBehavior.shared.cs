namespace Plugin.Maui.Audio;

/// <summary>
/// Plays an audio file packaged with the app when the associated view is tapped or clicked.
/// </summary>
/// <remarks>
/// <para>
/// A <see cref="Button"/> or <see cref="ImageButton"/> plays the audio file from its <c>Clicked</c> event.
/// Other views use a <see cref="TapGestureRecognizer"/>.
/// </para>
/// <para>
/// Each instance can be attached to a single view at a time. Do not share an instance between views,
/// for example through <c>Style.Behaviors</c>.
/// </para>
/// </remarks>
public class PlayAudioBehavior : Behavior<View>
{
	readonly object stateLock = new();
	readonly HashSet<LoadedPlayer> retiredPlayers = [];
	View? attachedView;
	TapGestureRecognizer? tapGestureRecognizer;
	int version;
	LoadedPlayer? currentPlayer;
	Task<LoadedPlayer?>? loadingTask;
	int loadingVersion;

	/// <summary>
	/// Identifies the <see cref="AudioFile"/> bindable property.
	/// </summary>
	public static readonly BindableProperty AudioFileProperty =
		BindableProperty.Create(
			nameof(AudioFile),
			typeof(string),
			typeof(PlayAudioBehavior),
			propertyChanged: OnAudioFileChanged);

	/// <summary>
	/// Occurs when the audio file cannot be loaded, playback cannot be started,
	/// or the audio player reports an error. Raised on the UI thread.
	/// </summary>
	public event EventHandler<PlayAudioBehaviorErrorEventArgs>? PlaybackFailed;

	/// <summary>
	/// Gets or sets the name of an audio file packaged with the app.
	/// </summary>
	public string? AudioFile
	{
		get => (string?)GetValue(AudioFileProperty);
		set => SetValue(AudioFileProperty, value);
	}

	/// <inheritdoc/>
	protected override void OnAttachedTo(View bindable)
	{
		if (attachedView is not null)
		{
			throw new InvalidOperationException(
				$"A {nameof(PlayAudioBehavior)} instance can only be attached to one view at a time. Create a separate instance for each view.");
		}

		base.OnAttachedTo(bindable);

		lock (stateLock)
		{
			attachedView = bindable;
			version++;
		}

		switch (bindable)
		{
			case Button button:
				button.Clicked += OnTriggered;
				break;
			case ImageButton imageButton:
				imageButton.Clicked += OnTriggered;
				break;
			default:
				tapGestureRecognizer = new TapGestureRecognizer();
				tapGestureRecognizer.Tapped += OnTriggered;
				bindable.GestureRecognizers.Add(tapGestureRecognizer);
				break;
		}

		bindable.Unloaded += OnAttachedViewUnloaded;
		bindable.HandlerChanged += OnAttachedViewHandlerChanged;
		bindable.BindingContextChanged += OnAttachedViewBindingContextChanged;

		// Applying the binding context can run user code, so do it after the behavior is fully wired.
		SetInheritedBindingContext(this, bindable.BindingContext);
	}

	/// <inheritdoc/>
	protected override void OnDetachingFrom(View bindable)
	{
		base.OnDetachingFrom(bindable);

		if (!ReferenceEquals(attachedView, bindable))
		{
			return;
		}

		bindable.BindingContextChanged -= OnAttachedViewBindingContextChanged;
		bindable.HandlerChanged -= OnAttachedViewHandlerChanged;
		bindable.Unloaded -= OnAttachedViewUnloaded;

		switch (bindable)
		{
			case Button button:
				button.Clicked -= OnTriggered;
				break;
			case ImageButton imageButton:
				imageButton.Clicked -= OnTriggered;
				break;
		}

		if (tapGestureRecognizer is not null)
		{
			tapGestureRecognizer.Tapped -= OnTriggered;
			bindable.GestureRecognizers.Remove(tapGestureRecognizer);
			tapGestureRecognizer = null;
		}

		LoadedPlayer? player;
		LoadedPlayer[] retired;
		lock (stateLock)
		{
			attachedView = null;
			version++;
			player = currentPlayer;
			currentPlayer = null;
			loadingTask = null;
			retired = [.. retiredPlayers];
			retiredPlayers.Clear();
		}

		player?.Dispose();
		foreach (var retiredPlayer in retired)
		{
			retiredPlayer.Dispose();
		}

		SetInheritedBindingContext(this, null);
	}

	static void OnAudioFileChanged(BindableObject bindable, object oldValue, object newValue)
	{
		var behavior = (PlayAudioBehavior)bindable;

		LoadedPlayer? player;
		lock (behavior.stateLock)
		{
			// Drop pending taps for the previous file.
			behavior.version++;
			player = behavior.currentPlayer;
			behavior.currentPlayer = null;
			behavior.loadingTask = null;
		}

		behavior.RetirePlayer(player);
	}

	void OnAttachedViewBindingContextChanged(object? sender, EventArgs e)
	{
		if (sender is View view)
		{
			SetInheritedBindingContext(this, view.BindingContext);
		}
	}

	void OnAttachedViewUnloaded(object? sender, EventArgs e) => RetireCurrentPlayer();

	void OnAttachedViewHandlerChanged(object? sender, EventArgs e)
	{
		if (sender is View { Handler: null })
		{
			RetireCurrentPlayer();
		}
	}

	async void OnTriggered(object? sender, EventArgs e)
	{
		View view;
		int requestVersion;
		lock (stateLock)
		{
			if (attachedView is null || !ReferenceEquals(sender, attachedView))
			{
				return;
			}

			view = attachedView;
			requestVersion = version;
		}

		LoadedPlayer? player = null;
		try
		{
			player = await GetAudioPlayerAsync(requestVersion);
			if (player is null)
			{
				return;
			}

			lock (stateLock)
			{
				// Holding the lock guarantees the player is not disposed while playback starts.
				if (version != requestVersion || !ReferenceEquals(currentPlayer, player))
				{
					return;
				}

				player.Play();
			}

			// The view may have been unloaded (for example by navigation) while the file was loading.
			// Let the sound finish, then release the player.
			if (!view.IsLoaded || view.Handler is null)
			{
				RetireCurrentPlayer();
			}
		}
		catch (Exception exception)
		{
			if (player is not null)
			{
				EvictPlayer(player);
			}

			if (!IsCurrent(requestVersion))
			{
				return;
			}

			System.Diagnostics.Trace.TraceError($"Unable to play audio file '{AudioFile}': {exception}");
			PlaybackFailed?.Invoke(this, exception is PlayerFailedException playerFailed
				? new PlayAudioBehaviorErrorEventArgs(playerFailed.PlayerError)
				: new PlayAudioBehaviorErrorEventArgs(exception));
		}
	}

	async Task<LoadedPlayer?> GetAudioPlayerAsync(int requestVersion)
	{
		TaskCompletionSource<LoadedPlayer?> loadCompletion;
		Task<LoadedPlayer?>? pendingLoad = null;
		string? audioFile = null;
		lock (stateLock)
		{
			if (version != requestVersion)
			{
				return null;
			}

			if (currentPlayer is not null)
			{
				return currentPlayer;
			}

			if (loadingTask is not null && loadingVersion == requestVersion)
			{
				pendingLoad = loadingTask;
				loadCompletion = null!;
			}
			else
			{
				audioFile = AudioFile;
				if (string.IsNullOrWhiteSpace(audioFile))
				{
					return null;
				}

				loadCompletion = new TaskCompletionSource<LoadedPlayer?>(TaskCreationOptions.RunContinuationsAsynchronously);
				loadingTask = loadCompletion.Task;
				loadingVersion = requestVersion;
			}
		}

		if (pendingLoad is not null)
		{
			try
			{
				return await AwaitLoadAsync(pendingLoad);
			}
			catch
			{
				// The tap that started the load reports the failure.
				return null;
			}
		}

		try
		{
			loadCompletion.SetResult(await LoadAudioPlayerAsync(requestVersion, audioFile!));
		}
		catch (Exception exception)
		{
			loadCompletion.SetException(exception);
		}

		return await AwaitLoadAsync(loadCompletion.Task);
	}

	async Task<LoadedPlayer?> AwaitLoadAsync(Task<LoadedPlayer?> task)
	{
		try
		{
			return await task;
		}
		finally
		{
			lock (stateLock)
			{
				if (ReferenceEquals(loadingTask, task))
				{
					loadingTask = null;
				}
			}
		}
	}

	async Task<LoadedPlayer?> LoadAudioPlayerAsync(int requestVersion, string audioFile)
	{
		var stream = await FileSystem.OpenAppPackageFileAsync(audioFile);

		if (!IsCurrent(requestVersion))
		{
			stream.Dispose();
			return null;
		}

		LoadedPlayer? player;
		try
		{
			player = new LoadedPlayer(this, AudioManager.Current.CreatePlayer(stream), stream);
		}
		catch
		{
			stream.Dispose();
			throw;
		}

		EventArgs? failure;
		lock (stateLock)
		{
			// The player can report an error while it is still opening, before it is published.
			failure = player.Failure ?? player.PlatformError;
			if (failure is null && attachedView is not null && version == requestVersion)
			{
				currentPlayer = player;
				return player;
			}
		}

		player.Dispose();
		return failure is null ? null : throw new PlayerFailedException(failure);
	}

	bool IsCurrent(int requestVersion)
	{
		lock (stateLock)
		{
			return attachedView is not null && version == requestVersion;
		}
	}

	void RetireCurrentPlayer()
	{
		LoadedPlayer? player;
		lock (stateLock)
		{
			player = currentPlayer;
			currentPlayer = null;
		}

		RetirePlayer(player);
	}

	void RetirePlayer(LoadedPlayer? player)
	{
		if (player is null)
		{
			return;
		}

		lock (stateLock)
		{
			// Keep a playing player alive until its sound finishes; OnPlayerEnded disposes it.
			if (player.IsPlaybackPending && attachedView is not null && player.CanOverlapReplacement)
			{
				retiredPlayers.Add(player);
			}
			else
			{
				player.Dispose();
				return;
			}
		}

		WatchRetiredPlayer(player);
	}

	// Fallback for players that never report the end of playback, for example after an audio
	// interruption that does not resume. Disposes the player once it has not been playing for two
	// consecutive checks, so a player that is briefly opening or buffering is not cut off.
	async void WatchRetiredPlayer(LoadedPlayer player)
	{
		try
		{
			var idleChecks = 0;
			while (true)
			{
				var delay = player.GetTimeUntilExpectedEnd() + TimeSpan.FromSeconds(1);
				await Task.Delay(delay < MinimumRetiredCheckInterval ? MinimumRetiredCheckInterval : delay);

				lock (stateLock)
				{
					if (!retiredPlayers.Contains(player))
					{
						return;
					}

					idleChecks = player.IsPlaying ? 0 : idleChecks + 1;
					if (idleChecks < 2)
					{
						continue;
					}

					retiredPlayers.Remove(player);
				}

				Dispatch(player.Dispose);
				return;
			}
		}
		catch (Exception exception)
		{
			System.Diagnostics.Trace.TraceError($"Unable to release a retired audio player: {exception}");
		}
	}

	static readonly TimeSpan MinimumRetiredCheckInterval = TimeSpan.FromSeconds(2);

	void EvictPlayer(LoadedPlayer player)
	{
		lock (stateLock)
		{
			player.IsPlaybackPending = false;
			retiredPlayers.Remove(player);
			if (ReferenceEquals(currentPlayer, player))
			{
				currentPlayer = null;
			}
		}

		player.Dispose();
	}

	void OnPlayerEnded(LoadedPlayer player)
	{
		bool dispose;
		lock (stateLock)
		{
			// On Windows, PlaybackEnded is raised on a background thread and can arrive after a tap
			// has already restarted the sound. Ignore it while the player is playing again.
			if (player.IsPlaybackPending && player.IsPlaying)
			{
				return;
			}

			player.IsPlaybackPending = false;
			dispose = retiredPlayers.Remove(player);
		}

		if (dispose)
		{
			Dispatch(player.Dispose);
		}
	}

	void OnPlayerError(LoadedPlayer player, EventArgs e)
	{
		bool report;
		int errorVersion;
		lock (stateLock)
		{
			player.IsPlaybackPending = false;
			player.Failure ??= e;

			// A failed native player cannot be reused; the next tap creates a new one.
			report = ReferenceEquals(currentPlayer, player);
			if (report)
			{
				currentPlayer = null;
			}
			else if (!retiredPlayers.Remove(player))
			{
				// Still loading: LoadAudioPlayerAsync sees the failure, disposes the player and reports it.
				return;
			}

			errorVersion = version;
		}

		System.Diagnostics.Trace.TraceError($"The audio player reported an error: {e}");

		// Always defer, so the player is never disposed from inside its own native callback.
		Dispatch(() =>
		{
			player.Dispose();

			if (report && IsCurrent(errorVersion))
			{
				PlaybackFailed?.Invoke(this, new PlayAudioBehaviorErrorEventArgs(e));
			}
		});
	}

	void Dispatch(Action action)
	{
		IDispatcher? dispatcher;
		lock (stateLock)
		{
			dispatcher = attachedView?.Dispatcher ?? Dispatcher;
		}

		if (dispatcher is null || !dispatcher.Dispatch(action))
		{
			action();
		}
	}

	sealed class PlayerFailedException(EventArgs playerError) : Exception("The audio player reported an error.")
	{
		public EventArgs PlayerError { get; } = playerError;
	}

	sealed class LoadedPlayer
	{
		readonly PlayAudioBehavior owner;
		readonly IAudioPlayer player;
		readonly Stream stream;
		int disposed;

		public LoadedPlayer(PlayAudioBehavior owner, IAudioPlayer player, Stream stream)
		{
			this.owner = owner;
			this.player = player;

			// Keep the stream alive with the player; some platforms read from it during playback.
			this.stream = stream;

			player.Error += OnError;
			player.PlaybackEnded += OnPlaybackEnded;
		}

		// Tracked here because IsPlaying can report false while a platform is still opening the media.
		// Only read or written while holding the owner's state lock.
		public bool IsPlaybackPending { get; set; }

		// The first error reported by the player. Only read or written while holding the owner's state lock.
		public EventArgs? Failure { get; set; }

		public bool IsPlaying => Volatile.Read(ref disposed) == 0 && player.IsPlaying;

		// Catches errors the platform raised before this wrapper subscribed, for example while
		// a Windows player was still opening its source inside CreatePlayer.
		public EventArgs? PlatformError => (player as AudioPlayer)?.LastError;

		// On Apple platforms, disposing a player configured to end the shared audio session would also stop
		// the replacement player, so the old sound must stop before the replacement is created.
		public bool CanOverlapReplacement =>
#if IOS || MACCATALYST
			(player as AudioPlayer)?.EndsSessionOnDispose != true;
#else
			true;
#endif

		public TimeSpan GetTimeUntilExpectedEnd()
		{
			var remaining = Volatile.Read(ref disposed) == 0 ? player.Duration - player.CurrentPosition : 0;
			return double.IsFinite(remaining) && remaining > 0
				? TimeSpan.FromSeconds(Math.Min(remaining, 60))
				: TimeSpan.Zero;
		}

		public void Play()
		{
			IsPlaybackPending = true;
			player.Play();
		}

		public void Dispose()
		{
			if (Interlocked.Exchange(ref disposed, 1) == 1)
			{
				return;
			}

			player.Error -= OnError;
			player.PlaybackEnded -= OnPlaybackEnded;

			try
			{
				player.Dispose();
			}
			finally
			{
				stream.Dispose();
			}
		}

		void OnError(object? sender, EventArgs e) => owner.OnPlayerError(this, e);

		void OnPlaybackEnded(object? sender, EventArgs e) => owner.OnPlayerEnded(this);
	}
}

/// <summary>
/// Provides details about a playback failure from <see cref="PlayAudioBehavior"/>.
/// </summary>
public sealed class PlayAudioBehaviorErrorEventArgs : EventArgs
{
	/// <summary>
	/// Initializes a new instance of the <see cref="PlayAudioBehaviorErrorEventArgs"/> class.
	/// </summary>
	/// <param name="exception">The exception that caused playback to fail.</param>
	public PlayAudioBehaviorErrorEventArgs(Exception exception)
	{
		Exception = exception ?? throw new ArgumentNullException(nameof(exception));
	}

	/// <summary>
	/// Initializes a new instance of the <see cref="PlayAudioBehaviorErrorEventArgs"/> class
	/// for an error reported by the audio player.
	/// </summary>
	/// <param name="playerError">The error reported by the audio player.</param>
	public PlayAudioBehaviorErrorEventArgs(EventArgs playerError)
	{
		PlayerError = playerError ?? throw new ArgumentNullException(nameof(playerError));
	}

	/// <summary>
	/// Gets the exception that caused playback to fail, or <see langword="null"/> when the
	/// error was reported by the audio player.
	/// </summary>
	public Exception? Exception { get; }

	/// <summary>
	/// Gets the error reported by the audio player, or <see langword="null"/> when playback
	/// failed before the player reported an error.
	/// </summary>
	public EventArgs? PlayerError { get; }
}
