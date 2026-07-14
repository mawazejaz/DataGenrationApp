using System.Diagnostics;

namespace CoreLibrary.Metrics
{
	public enum EnergySource
	{
		/// <summary>No energy figure available at all.</summary>
		Unavailable,

		/// <summary>
		/// Read from the CPU's own energy counter (Intel RAPL). This is a real hardware
		/// measurement of package energy, not a model.
		/// </summary>
		MeasuredRapl,

		/// <summary>
		/// NOT a measurement. Derived as (CPU seconds consumed by this process) x (assumed
		/// package power in watts). Report it as an estimate and state the assumed TDP, or a
		/// reviewer will - rightly - treat it as fabricated data.
		/// </summary>
		EstimatedFromCpuTime
	}

	/// <summary>
	/// Best-effort CPU energy accounting.
	///
	/// Preference order:
	///   1. Intel RAPL via /sys/class/powercap (Linux). A true hardware counter, in joules.
	///      Commonly unreadable inside a VM or without root - we degrade rather than guess.
	///   2. A CPU-time x TDP model, explicitly flagged as an estimate.
	///
	/// If you need defensible power numbers for publication, an external wall-socket meter or
	/// the host's power telemetry beats both of these. Say in the paper which one you used.
	/// </summary>
	public sealed class EnergyReader
	{
		private const string RaplRoot = "/sys/class/powercap";

		private readonly string? _raplEnergyFile;
		private readonly double _assumedWatts;
		private readonly double? _startJoules;

		public EnergyReader(double assumedCpuWatts)
		{
			_assumedWatts = assumedCpuWatts;
			_raplEnergyFile = FindRaplCounter();
			_startJoules = ReadRaplJoules();
		}

		public EnergySource Source => _startJoules.HasValue
			? EnergySource.MeasuredRapl
			: _assumedWatts > 0
				? EnergySource.EstimatedFromCpuTime
				: EnergySource.Unavailable;

		/// <summary>Human-readable provenance, written straight into the run log.</summary>
		public string SourceDescription => Source switch
		{
			EnergySource.MeasuredRapl =>
				$"MEASURED - Intel RAPL package counter ({_raplEnergyFile})",
			EnergySource.EstimatedFromCpuTime =>
				$"ESTIMATE (not measured) - model: CPU-time x {_assumedWatts:F1} W assumed package power",
			_ => "UNAVAILABLE"
		};

		/// <summary>
		/// Energy attributable to this run, in joules. Null when unavailable.
		/// Check <see cref="Source"/> before quoting this anywhere.
		/// </summary>
		public double? EnergyJoules(TimeSpan cpuTimeConsumed)
		{
			if (_startJoules.HasValue)
			{
				var now = ReadRaplJoules();

				if (now.HasValue)
				{
					var delta = now.Value - _startJoules.Value;

					// RAPL counters are fixed-width and wrap. A negative delta means we wrapped;
					// we cannot recover the true value, so report nothing rather than nonsense.
					return delta >= 0 ? delta : null;
				}
			}

			if (_assumedWatts > 0)
			{
				return cpuTimeConsumed.TotalSeconds * _assumedWatts;
			}

			return null;
		}

		private static string? FindRaplCounter()
		{
			if (!OperatingSystem.IsLinux() || !Directory.Exists(RaplRoot))
			{
				return null;
			}

			try
			{
				// intel-rapl:0 is the package domain.
				foreach (var domain in Directory.EnumerateDirectories(RaplRoot, "intel-rapl:*"))
				{
					var file = Path.Combine(domain, "energy_uj");

					if (File.Exists(file))
					{
						// Readable? Root is often required.
						_ = File.ReadAllText(file);
						return file;
					}
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"RAPL unavailable: {ex.Message}");
			}

			return null;
		}

		private double? ReadRaplJoules()
		{
			if (_raplEnergyFile is null)
			{
				return null;
			}

			try
			{
				var text = File.ReadAllText(_raplEnergyFile).Trim();
				return double.TryParse(text, out var microJoules) ? microJoules / 1_000_000.0 : null;
			}
			catch
			{
				return null;
			}
		}
	}
}
