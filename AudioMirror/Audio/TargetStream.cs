using System.Runtime.InteropServices;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Audio;

/// <summary>
/// One copy: plays the source’s audio on another playback device, through a buffer that <see cref="QueueController"/> keeps
/// at a fixed length. Windows converts the source’s format to the device’s and applies the controller’s small speed changes.
/// </summary>
internal sealed class TargetStream : IDisposable
{
	/// <summary>Speed changes smaller than this, 1 part per million, are not worth a call.</summary>
	private const double RatioStep = 1e-6;

	/// <summary>Room in the device’s buffer beyond the target and the tolerance.</summary>
	private const long SpareBufferTime = 100 * REFTIMES_PER_MILLISEC;

	private readonly IAudioClient _client;
	private readonly IAudioRenderClient _render;
	private readonly IAudioClockAdjustment _speed;
	private readonly IAudioClock _clock;
	private readonly QueueController _controller;
	private readonly int _blockAlign;
	private readonly int _bufferFrames;
	private readonly int _sampleRate;
	private readonly double _framesPerClockUnit;
	private double _appliedRatio = 1;

	/// <param name="device">The playback device to copy to.</param>
	/// <param name="format">The source’s format.</param>
	/// <param name="sourcePeriod">The source engine’s period: how often a packet arrives.</param>
	public TargetStream(IMMDevice device, WaveFormatExtensible format, long sourcePeriod)
	{
		_sampleRate = (int)format.SamplesPerSec;
		_blockAlign = format.BlockAlign;
		_client = AudioDevices.Activate<IAudioClient>(device);
		var formatCopy = Marshal.AllocCoTaskMem(Marshal.SizeOf<WaveFormatExtensible>());
		try
		{
			Marshal.StructureToPtr(format, formatCopy, false);
			_client.GetDevicePeriod(out var targetPeriod, out _);
			_controller = QueueController.ForDevices(_sampleRate, sourcePeriod, targetPeriod);
			var flags = AUDCLNT_STREAMFLAGS_RATEADJUST | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM
				| AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY | AUDCLNT_STREAMFLAGS_NOPERSIST;
			// Room for the longest delay, so that a new one needs no new stream.
			var mostFrames = _controller.TargetFor(LagAlignment.MostDelayMilliseconds) + _controller.ToleranceFrames;
			var bufferTime = mostFrames * REFTIMES_PER_SEC / _sampleRate + SpareBufferTime;
			Marshal.ThrowExceptionForHR(_client.Initialize(AudioClientShareMode.Shared, flags, bufferTime, 0, formatCopy, IntPtr.Zero));
			_client.GetBufferSize(out var bufferFrames);
			_bufferFrames = (int)bufferFrames;
			_render = AudioDevices.GetService<IAudioRenderClient>(_client);
			_speed = AudioDevices.GetService<IAudioClockAdjustment>(_client);
			_clock = AudioDevices.GetService<IAudioClock>(_client);
			_clock.GetFrequency(out var frequency);
			_framesPerClockUnit = _sampleRate / (double)frequency;
			_client.Start();
		}
		catch
		{
			Dispose();
			throw;
		}
		finally
		{
			Marshal.FreeCoTaskMem(formatCopy);
		}
	}

	/// <summary>Gives this copy another extra delay, in milliseconds: the sound moves with the next packets, and the copy plays on.</summary>
	public void SetDelay(int milliseconds) => _controller.SetDelay(milliseconds);

	/// <summary>Audio waiting to play on the device, in milliseconds, averaged: the copy plays about this much later.</summary>
	public double BufferMilliseconds => _controller.AverageFrames * 1000 / _sampleRate;

	/// <summary>How much faster (+) or slower (-) than normal the copy plays to follow the source’s clock, per million.</summary>
	public double SpeedPartsPerMillion => (_controller.Ratio - 1) * 1_000_000;

	public long Dropouts => _controller.Dropouts;

	/// <summary>Writes one packet of the source’s audio.</summary>
	/// <param name="data">The packet’s frames, in the source’s format.</param>
	/// <param name="frames">Frames in the packet.</param>
	/// <param name="silent">True when the packet is silence, so <paramref name="data"/> is not read.</param>
	/// <param name="resumed">True for the first packet after a pause.</param>
	public void Write(IntPtr data, int frames, bool silent, bool resumed)
	{
		_client.GetCurrentPadding(out var padding);
		var buffered = (int)padding;
		var plan = _controller.Plan(buffered, frames, resumed);
		var space = _bufferFrames - buffered;
		var silence = Math.Min(plan.Silence, space);
		WriteSilence(silence);
		var count = Math.Min(frames - plan.Skip, space - silence);
		if (count > 0)
		{
			if (silent)
				WriteSilence(count);
			else
				WriteData(data + plan.Skip * _blockAlign, count);
		}
		_clock.GetPosition(out var position, out _);
		_controller.Observe(buffered + silence + count, frames, position * _framesPerClockUnit);
		var ratio = _controller.Ratio;
		if (Math.Abs(ratio - _appliedRatio) >= RatioStep)
		{
			// Microsoft wants no such call on a real-time thread, which must never wait. This one may, a little: the call takes about
			// 0.3 ms, and the buffer has a margin for a thread that is late.
			_speed.SetSampleRate((float)(_sampleRate * ratio));
			_appliedRatio = ratio;
		}
	}

	private void WriteSilence(int frames)
	{
		if (frames <= 0)
			return;
		_render.GetBuffer((uint)frames, out _);
		_render.ReleaseBuffer((uint)frames, AUDCLNT_BUFFERFLAGS_SILENT);
	}

	private unsafe void WriteData(IntPtr data, int frames)
	{
		_render.GetBuffer((uint)frames, out var buffer);
		var bytes = (long)frames * _blockAlign;
		Buffer.MemoryCopy((void*)data, (void*)buffer, bytes, bytes);
		_render.ReleaseBuffer((uint)frames, 0);
	}

	/// <summary>Stops the copy and closes its stream at once. Also called when the constructor fails, with some services not yet got.</summary>
	public void Dispose()
	{
		try
		{
			_client.Stop();
		}
		catch (COMException)
		{
			// The device is already gone: there is nothing left to stop.
		}
		AudioDevices.Release(_render);
		AudioDevices.Release(_speed);
		AudioDevices.Release(_clock);
		AudioDevices.Release(_client);
	}
}
