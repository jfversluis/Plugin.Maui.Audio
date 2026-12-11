namespace Plugin.Maui.Audio;

/// <summary>
/// Implementation of <see cref="IAudioManager"/> providing the ability to create audio playback and recording instances.
/// </summary>
public class AudioManager : IAudioManager
{
	static IAudioManager? currentImplementation;

	/// <summary>
	/// Gets the current implementation of the audio manager.
	/// </summary>
	public static IAudioManager Current => currentImplementation ??= new AudioManager();

	/// <inheritdoc cref="IAudioManager.DefaultPlayerOptions"/>
	public AudioPlayerOptions DefaultPlayerOptions { get; set; } = new();

	/// <inheritdoc cref="IAudioManager.DefaultRecorderOptions"/>
	public AudioRecorderOptions DefaultRecorderOptions { get; set; } = new();

	/// <inheritdoc cref="IAudioManager.DefaultStreamerOptions"/>
	public AudioStreamOptions DefaultStreamerOptions { get; set; } = new();

	/// <inheritdoc cref="IAudioManager.CreatePlayer(AudioPlayerOptions)" />
	public IAudioPlayer CreatePlayer(AudioPlayerOptions? options = default)
	{
		return new AudioPlayer(options ?? DefaultPlayerOptions);
	}

	/// <inheritdoc cref="IAudioManager.CreatePlayer(Stream, AudioPlayerOptions)" />
	public IAudioPlayer CreatePlayer(Stream audioStream, AudioPlayerOptions? options = default)
	{
		ArgumentNullException.ThrowIfNull(audioStream);

		return new AudioPlayer(audioStream, options ?? DefaultPlayerOptions);
	}

	/// <inheritdoc cref="IAudioManager.CreatePlayer(string, AudioPlayerOptions)" />
	public IAudioPlayer CreatePlayer(string fileName, AudioPlayerOptions? options = default)
	{
		ArgumentNullException.ThrowIfNull(fileName);

		return new AudioPlayer(fileName, options ?? DefaultPlayerOptions);
	}

	/// <inheritdoc />
	public async Task<IAudioPlayer> CreatePlayerFromFileAsync(string filePath, AudioPlayerOptions? options = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

		if (!Path.IsPathFullyQualified(filePath))
		{
			throw new ArgumentException("The audio file path must be fully qualified.", nameof(filePath));
		}

		return await AudioPlayer.CreateFromFileAsync(Path.GetFullPath(filePath), options ?? DefaultPlayerOptions).ConfigureAwait(false);
	}

	/// <inheritdoc cref="IAudioManager.CreateAsyncPlayer(string, AudioPlayerOptions)" />
	public AsyncAudioPlayer CreateAsyncPlayer(Stream audioStream, AudioPlayerOptions? options = default) => new(CreatePlayer(audioStream));

	/// <inheritdoc cref="IAudioManager.CreateAsyncPlayer(string, AudioPlayerOptions)" />
	public AsyncAudioPlayer CreateAsyncPlayer(string fileName, AudioPlayerOptions? options = default) => new(CreatePlayer(fileName));

	/// <inheritdoc cref="IAudioManager.CreateRecorder(AudioRecorderOptions)" />
	public IAudioRecorder CreateRecorder(AudioRecorderOptions? options = default)
	{
		return new AudioRecorder(options ?? DefaultRecorderOptions);
	}

	/// <inheritdoc cref="IAudioManager.CreateStreamer()" />
	public IAudioStreamer CreateStreamer()
	{
		return new AudioStreamer();
	}
}
