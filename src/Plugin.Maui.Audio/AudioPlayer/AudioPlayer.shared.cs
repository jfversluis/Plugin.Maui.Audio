namespace Plugin.Maui.Audio;

public partial class AudioPlayer : IAudioPlayer
{
#if ANDROID || IOS || MACCATALYST
	internal static Task<IAudioPlayer> CreateFromFileAsync(string filePath, AudioPlayerOptions options)
		=> Task.FromResult<IAudioPlayer>(new AudioPlayer(filePath, options));
#endif

#pragma warning disable CS0067

	/// <summary>
	/// Raised when an error occurred while loading media or playing.
	/// </summary>
	public event EventHandler? Error;

	/// <summary>
	/// Raised when audio playback completes successfully.
	/// </summary>
	public event EventHandler? PlaybackEnded;

#pragma warning restore CS0067
	/// <summary>
	/// Finalizer that ensures unmanaged resources are freed.
	/// </summary>
	~AudioPlayer()
	{
		Dispose(false);
	}


	/// <summary>
	/// Something bad happened while loading media or playing.
	/// </summary>
	/// <param name="error">Native platform error</param>
	protected virtual void OnError(EventArgs error)
	{
		Interlocked.CompareExchange(ref lastError, error, null);
		Error?.Invoke(this, error);
	}

	EventArgs? lastError;

	/// <summary>
	/// The first error reported by this player, including errors raised before any handler was subscribed.
	/// </summary>
	internal EventArgs? LastError => Volatile.Read(ref lastError);

	/// <summary>
	/// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
	/// </summary>
	public void Dispose()
	{
		Dispose(true);

		GC.SuppressFinalize(this);
	}
}
