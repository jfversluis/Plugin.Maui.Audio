namespace Plugin.Maui.Audio;

/// <summary>
/// Provides the ability to create audio playback and recording instances.
/// </summary>
public interface IAudioManager
{
	/// <summary>
	/// Gets or sets the default options to use when creating a new <see cref="IAudioPlayer"/>.
	/// </summary>
	AudioPlayerOptions DefaultPlayerOptions { get; set; }

	/// <summary>
	/// Gets or sets the default options to use when creating a new <see cref="IAudioRecorder"/>.
	/// </summary>
	AudioRecorderOptions DefaultRecorderOptions { get; set; }

	/// <summary>
	/// Gets or sets the default options to use when creating a new <see cref="IAudioStreamer"/>.
	/// </summary>
	AudioStreamOptions DefaultStreamerOptions { get; set; }

	/// <summary>
	/// Creates a new <see cref="IAudioPlayer"/> with with an empty source.
	/// </summary>
	/// <param name="options">Options to configure the audio player behavior, or null to use the default options.</param>
	/// <returns>A new <see cref="IAudioPlayer"/> with an empty source.</returns>
	IAudioPlayer CreatePlayer(AudioPlayerOptions? options = default);

	/// <summary>
	/// Creates a new <see cref="IAudioPlayer"/> with the supplied <paramref name="audioStream"/> ready to play.
	/// </summary>
	/// <param name="audioStream">The <see cref="Stream"/> containing the audio to play.</param>
	/// <param name="options">Options to configure the audio player behavior, or null to use the default options.</param>
	/// <returns>A new <see cref="IAudioPlayer"/> with the supplied <paramref name="audioStream"/> ready to play.</returns>
	IAudioPlayer CreatePlayer(Stream audioStream, AudioPlayerOptions? options = default);

	/// <summary>
	/// Creates a new <see cref="IAudioPlayer"/> with the supplied <paramref name="fileName"/> ready to play.
	/// </summary>
	/// <param name="fileName">The name of the file containing the audio to play.</param>
	/// <param name="options">Options to configure the audio player behavior, or null to use the default options.</param>
	/// <returns>A new <see cref="IAudioPlayer"/> with the supplied <paramref name="fileName"/> ready to play.</returns>
	IAudioPlayer CreatePlayer(string fileName, AudioPlayerOptions? options = default);

	/// <summary>
	/// Creates a new <see cref="IAudioPlayer"/> for an audio file at an absolute local path.
	/// </summary>
	/// <param name="filePath">The fully qualified path to a local audio file the app has permission to read.</param>
	/// <param name="options">Options to configure the audio player behavior, or null to use the default options.</param>
	/// <returns>A task that returns a new <see cref="IAudioPlayer"/> for the file.</returns>
	/// <exception cref="ArgumentNullException"><paramref name="filePath"/> is null.</exception>
	/// <exception cref="ArgumentException"><paramref name="filePath"/> is empty, whitespace, or not fully qualified.</exception>
	/// <exception cref="FailedToLoadAudioException">The audio could not be loaded.</exception>
	/// <exception cref="NotSupportedException">This audio manager or platform does not support playback from a file path.</exception>
	Task<IAudioPlayer> CreatePlayerFromFileAsync(string filePath, AudioPlayerOptions? options = default)
		=> Task.FromException<IAudioPlayer>(new NotSupportedException("This audio manager does not support playback from a file path."));

	/// <summary>Creates a new AsyncAudioPlayer with the supplied audioStream ready to play audio using async/await.</summary>
	/// <param name="audioStream">The Stream containing the audio to play.</param>
	/// <param name="options">Options to configure the audio player behavior, or null to use the default options.</param>
	/// <returns>A new AsyncAudioPlayer with the supplied audioStream ready to play.</returns>
	AsyncAudioPlayer CreateAsyncPlayer(Stream audioStream, AudioPlayerOptions? options = default);

	/// <summary>Creates a new AsyncAudioPlayer with the supplied fileName ready to play audio using async/await.</summary>
	/// <param name="fileName">The name of the file containing the audio to play.</param>
	/// <param name="options">Options to configure the audio player behavior, or null to use the default options.</param>
	/// <returns>A new AsyncAudioPlayer with the supplied fileName ready to play.</returns>
	AsyncAudioPlayer CreateAsyncPlayer(string fileName, AudioPlayerOptions? options = default);

	/// <summary>
	/// Creates a new <see cref="IAudioRecorder"/> ready to begin recording audio from the current device.
	/// </summary>
	/// <param name="options">Options to configure the audio recorder behavior, or null to use the default options.</param>
	/// <returns>A new <see cref="IAudioRecorder"/> ready to begin recording.</returns>
	IAudioRecorder CreateRecorder(AudioRecorderOptions? options = default);

	/// <summary>
	/// Creates a new <see cref="IAudioStreamer"/> ready to begin streaming audio from the current device.
	/// </summary>
	/// <returns>A new <see cref="IAudioRecorder"/> ready to begin streaming.</returns>
	IAudioStreamer CreateStreamer();
}
