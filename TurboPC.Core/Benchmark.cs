using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace TurboPC.Core;

// Spread = variazione delle misure ripetute (±%): sotto il 3% il risultato è molto affidabile.
public record CpuResult(double Single, double Multi, int Threads, double Spread);

public record RamResult(double ReadGBs, double WriteGBs, double CopyGBs, double LatencyNs, double Spread);

public record GpuResult(string Name, double Tflops, double BandwidthGBs, string? Error, double Spread = 0);

public record DiskBenchResult(string Volume, double SeqReadMBs, double SeqWriteMBs, double Rnd4kReadMBs, double Rnd4kReadIops, double Rnd4kQdReadMBs, double Rnd4kQdReadIops, double Rnd4kWriteMBs, double Rnd4kWriteIops, double Spread);

public record BenchConditions(double CpuLoad, bool OnBattery, string PowerPlan, List<string> Warnings);

internal static class BenchStat
{
	public static double Median(IReadOnlyList<double> v)
	{
		if (v.Count == 0)
		{
			return 0;
		}
		double[] s = v.OrderBy((double x) => x).ToArray();
		int n = s.Length;
		return (n % 2 == 1) ? s[n / 2] : ((s[n / 2 - 1] + s[n / 2]) / 2.0);
	}

	// Metà della distanza tra il 10° e il 90° percentile, in % della mediana.
	public static double Spread(IReadOnlyList<double> v)
	{
		if (v.Count < 3)
		{
			return 0;
		}
		double[] s = v.OrderBy((double x) => x).ToArray();
		double lo = s[(int)Math.Floor((s.Length - 1) * 0.1)];
		double hi = s[(int)Math.Ceiling((s.Length - 1) * 0.9)];
		double m = Median(v);
		return (m > 0) ? ((hi - lo) / 2.0 / m * 100.0) : 0;
	}
}

public static class Benchmark
{
	// Versione del metodo di misura: risultati con versioni diverse non sono confrontabili.
	public const int MethodVersion = 3;

	// ---------------- CONDIZIONI ----------------

	[StructLayout(LayoutKind.Sequential)]
	private struct SystemPowerStatus
	{
		public byte ACLineStatus;
		public byte BatteryFlag;
		public byte BatteryLifePercent;
		public byte SystemStatusFlag;
		public int BatteryLifeTime;
		public int BatteryFullLifeTime;
	}

	[DllImport("kernel32.dll")]
	private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

	public static string ActivePowerPlan()
	{
		try
		{
			ProcessStartInfo psi = new ProcessStartInfo("powercfg", "/getactivescheme")
			{
				RedirectStandardOutput = true,
				UseShellExecute = false,
				CreateNoWindow = true,
				StandardOutputEncoding = Encoding.UTF8
			};
			using Process p = Process.Start(psi)!;
			string o = p.StandardOutput.ReadToEnd();
			p.WaitForExit(5000);
			Match m = Regex.Match(o, "\\(([^)]*)\\)\\s*\\*?\\s*$", RegexOptions.Multiline);
			return m.Success ? m.Groups[1].Value.Trim() : "";
		}
		catch
		{
			return "";
		}
	}

	// Controlla che il PC sia pronto per misure affidabili (dura circa 1 secondo).
	public static BenchConditions CheckConditions()
	{
		double load = 0;
		if (Native.GetSystemTimes(out long i1, out long k1, out long u1))
		{
			Thread.Sleep(1000);
			if (Native.GetSystemTimes(out long i2, out long k2, out long u2))
			{
				long total = k2 + u2 - (k1 + u1);
				long idle = i2 - i1;
				load = (total > 0) ? Math.Clamp(100.0 * (total - idle) / total, 0, 100) : 0;
			}
		}
		bool battery = GetSystemPowerStatus(out SystemPowerStatus ps) && ps.ACLineStatus == 0;
		string plan = ActivePowerPlan();
		List<string> warn = new List<string>();
		if (load > 12)
		{
			warn.Add($"Il processore era già occupato al {load:0}% da altri programmi: chiudili, altrimenti i punteggi escono più bassi.");
		}
		if (battery)
		{
			warn.Add("Il portatile va a batteria: collega l'alimentatore, a batteria le prestazioni sono ridotte.");
		}
		if (plan.IndexOf("risparmio", StringComparison.OrdinalIgnoreCase) >= 0 || plan.IndexOf("saver", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			warn.Add("È attivo il piano energetico «" + plan + "»: i risultati saranno più bassi del normale.");
		}
		return new BenchConditions(load, battery, plan, warn);
	}

	// ---------------- CPU ----------------

	// Punteggio: 1000 = un AMD Ryzen 9 9900X in single-core (media geometrica di tre prove).
	// Valori misurati su quel processore con un solo core (operazioni al secondo).
	private const double RefIntOps = 330_000_000.0;
	private const double RefFpOps = 24_700_000_000.0;
	private const double RefMemOps = 468_000_000.0;

	public const string CpuRefName = "AMD Ryzen 9 9900X";

	// Punteggio multi-core dello stesso Ryzen 9 9900X (12 core / 24 thread).
	public const double CpuRefMulti = 12_300.0;

	public static string CpuTier(double single)
	{
		if (single >= 850)
		{
			return "fascia alta";
		}
		if (single >= 600)
		{
			return "buona";
		}
		if (single >= 400)
		{
			return "media";
		}
		return "base";
	}

	private const int CpuIntBuf = 256 * 1024;
	private const int CpuFpLen = 4096;
	private const int CpuMemLen = 1 << 20;

	private sealed class CpuState
	{
		public readonly byte[] Buf = new byte[CpuIntBuf];
		public readonly float[] A = new float[CpuFpLen];
		public readonly float[] B = new float[CpuFpLen];
		public readonly int[] Next = new int[CpuMemLen];

		public CpuState(int seed)
		{
			// Stessi dati su ogni PC (seme fisso): il lavoro svolto è identico ovunque.
			Random r = new Random(seed);
			r.NextBytes(Buf);
			for (int i = 0; i < CpuFpLen; i++)
			{
				A[i] = 0.5f + (float)r.NextDouble() * 0.5f;
				B[i] = (float)r.NextDouble() * 1e-3f;
			}
			// Un unico ciclo casuale su 4 MB: ogni lettura dipende dalla precedente.
			int[] perm = new int[CpuMemLen];
			for (int i = 0; i < CpuMemLen; i++)
			{
				perm[i] = i;
			}
			for (int i = CpuMemLen - 1; i > 0; i--)
			{
				int j = r.Next(i + 1);
				(perm[i], perm[j]) = (perm[j], perm[i]);
			}
			for (int i = 0; i < CpuMemLen; i++)
			{
				Next[perm[i]] = perm[(i + 1) & (CpuMemLen - 1)];
			}
		}
	}

	// Lavoro "da programma normale": lettura di dati, salti imprevedibili, hash, istogramma.
	[MethodImpl(MethodImplOptions.AggressiveOptimization)]
	private static long CpuIntKernel(CpuState s, long n)
	{
		byte[] buf = s.Buf;
		ulong h1 = 1, h2 = 2, h3 = 3, h4 = 4;
		int pos = 0;
		int[] hist = new int[256];
		for (long i = 0; i < n; i++)
		{
			byte b = buf[pos];
			hist[b]++;
			if (b < 96)
			{
				h1 = (h1 ^ b) * 0x100000001B3UL;
				pos += 1;
			}
			else if (b < 192)
			{
				h2 = BitOperations.RotateLeft(h2 + b, 13);
				pos += 3;
			}
			else
			{
				h3 ^= h1 + (h2 >> 3);
				h4 += h3 * 3;
				pos += 7;
			}
			pos &= CpuIntBuf - 1;
		}
		return (long)(h1 ^ h2 ^ h3 ^ h4) + hist[7];
	}

	// Calcolo vettoriale in virgola mobile (come grafica, audio, video).
	[MethodImpl(MethodImplOptions.AggressiveOptimization)]
	private static long CpuFpKernel(CpuState s, long n)
	{
		float[] a = s.A;
		float[] b = s.B;
		if (!Vector256.IsHardwareAccelerated)
		{
			return CpuFpKernel128(a, b, n);
		}
		Vector256<float> c0 = Vector256<float>.Zero, c1 = c0, c2 = c0, c3 = c0;
		for (long done = 0; done < n; done += CpuFpLen)
		{
			for (int j = 0; j < CpuFpLen; j += 32)
			{
				c0 += Vector256.Create(a, j) * Vector256.Create(b, j);
				c1 += Vector256.Create(a, j + 8) * Vector256.Create(b, j + 8);
				c2 += Vector256.Create(a, j + 16) * Vector256.Create(b, j + 16);
				c3 += Vector256.Create(a, j + 24) * Vector256.Create(b, j + 24);
			}
		}
		return (long)Vector256.Sum(c0 + c1 + c2 + c3);
	}

	// Stesso lavoro con vettori da 128 bit, per i processori senza AVX.
	[MethodImpl(MethodImplOptions.AggressiveOptimization)]
	private static long CpuFpKernel128(float[] a, float[] b, long n)
	{
		Vector128<float> c0 = Vector128<float>.Zero, c1 = c0, c2 = c0, c3 = c0, c4 = c0, c5 = c0, c6 = c0, c7 = c0;
		for (long done = 0; done < n; done += CpuFpLen)
		{
			for (int j = 0; j < CpuFpLen; j += 32)
			{
				c0 += Vector128.Create(a, j) * Vector128.Create(b, j);
				c1 += Vector128.Create(a, j + 4) * Vector128.Create(b, j + 4);
				c2 += Vector128.Create(a, j + 8) * Vector128.Create(b, j + 8);
				c3 += Vector128.Create(a, j + 12) * Vector128.Create(b, j + 12);
				c4 += Vector128.Create(a, j + 16) * Vector128.Create(b, j + 16);
				c5 += Vector128.Create(a, j + 20) * Vector128.Create(b, j + 20);
				c6 += Vector128.Create(a, j + 24) * Vector128.Create(b, j + 24);
				c7 += Vector128.Create(a, j + 28) * Vector128.Create(b, j + 28);
			}
		}
		return (long)Vector128.Sum(c0 + c1 + c2 + c3 + c4 + c5 + c6 + c7);
	}

	// Accessi sparsi in memoria (cache e RAM): quattro catene indipendenti.
	[MethodImpl(MethodImplOptions.AggressiveOptimization)]
	private static long CpuMemKernel(CpuState s, long n)
	{
		int[] nx = s.Next;
		int p0 = 0, p1 = CpuMemLen / 4, p2 = CpuMemLen / 2, p3 = 3 * CpuMemLen / 4;
		for (long i = 0; i < n; i += 4)
		{
			p0 = nx[p0];
			p1 = nx[p1];
			p2 = nx[p2];
			p3 = nx[p3];
		}
		return p0 + p1 + p2 + p3;
	}

	// Fa lavorare i thread senza pause e misura la velocità in finestre di tempo successive:
	// la prima finestra (riscaldamento) viene scartata, delle altre si prende la mediana.
	private static List<double> MeasureWindows(Func<CpuState, long, long> kernel, long chunk, int threads, int windows, int windowMs, CancellationToken ct)
	{
		long total = 0;
		long sink = 0;
		int stop = 0;
		using CountdownEvent ready = new CountdownEvent(threads);
		using ManualResetEventSlim go = new ManualResetEventSlim();
		Thread[] workers = new Thread[threads];
		for (int t = 0; t < threads; t++)
		{
			int id = t;
			workers[t] = new Thread(() =>
			{
				CpuState s = new CpuState(id + 1);
				long local = kernel(s, chunk);
				ready.Signal();
				go.Wait();
				while (Volatile.Read(ref stop) == 0)
				{
					local += kernel(s, chunk);
					Interlocked.Add(ref total, chunk);
				}
				Interlocked.Add(ref sink, local);
			})
			{
				IsBackground = true,
				Priority = ThreadPriority.AboveNormal
			};
		}
		foreach (Thread w in workers)
		{
			w.Start();
		}
		ready.Wait();
		Stopwatch sw = Stopwatch.StartNew();
		go.Set();
		List<double> rates = new List<double>();
		try
		{
			Thread.Sleep(windowMs);
			long prevOps = Interlocked.Read(ref total);
			double prevT = sw.Elapsed.TotalSeconds;
			for (int w = 0; w < windows && !ct.IsCancellationRequested; w++)
			{
				Thread.Sleep(windowMs);
				long ops = Interlocked.Read(ref total);
				double t = sw.Elapsed.TotalSeconds;
				rates.Add((ops - prevOps) / (t - prevT));
				prevOps = ops;
				prevT = t;
			}
		}
		finally
		{
			Volatile.Write(ref stop, 1);
			foreach (Thread w in workers)
			{
				w.Join();
			}
		}
		GC.KeepAlive(sink);
		return rates;
	}

	private static (double Score, double Spread) CpuScore(int threads, int windowMs, CancellationToken ct)
	{
		List<double> i = MeasureWindows(CpuIntKernel, 250_000, threads, 6, windowMs, ct);
		List<double> f = MeasureWindows(CpuFpKernel, CpuFpLen * 50, threads, 6, windowMs, ct);
		List<double> m = MeasureWindows(CpuMemKernel, 100_000, threads, 6, windowMs, ct);
		double score = Math.Cbrt(BenchStat.Median(i) / RefIntOps * (BenchStat.Median(f) / RefFpOps) * (BenchStat.Median(m) / RefMemOps)) * 1000.0;
		double spread = (BenchStat.Spread(i) + BenchStat.Spread(f) + BenchStat.Spread(m)) / 3.0;
		return (score, spread);
	}

	public static CpuResult RunCpu(Action<string> progress, CancellationToken ct)
	{
		progress("CPU: test single-core (un solo core)…");
		var single = CpuScore(1, 250, ct);
		int threads = Environment.ProcessorCount;
		progress($"CPU: test multi-core ({threads} thread)…");
		var multi = CpuScore(threads, 300, ct);
		return new CpuResult(single.Score, multi.Score, threads, Math.Max(single.Spread, multi.Spread));
	}

	// Solo per la taratura: velocità grezze delle tre prove su un core.
	public static (double Int, double Fp, double Mem) CalibrateCpu()
	{
		return (BenchStat.Median(MeasureWindows(CpuIntKernel, 250_000, 1, 6, 250, default)), BenchStat.Median(MeasureWindows(CpuFpKernel, CpuFpLen * 50, 1, 6, 250, default)), BenchStat.Median(MeasureWindows(CpuMemKernel, 100_000, 1, 6, 250, default)));
	}

	// ---------------- RAM ----------------

	public static unsafe RamResult RunRam(Action<string> progress, CancellationToken ct)
	{
		long avail = SystemInfo.GetMemory().Available;
		// 512 MB (almeno 256 MB): molto più grande di qualsiasi cache, anche dei processori X3D.
		long size = (avail > 3L << 30) ? (512L << 20) : (256L << 20);
		int threads = Environment.ProcessorCount;
		ThreadPool.GetMinThreads(out int minW, out int minIo);
		ThreadPool.SetMinThreads(Math.Max(minW, threads), minIo);
		byte* a = (byte*)NativeMemory.AlignedAlloc((nuint)size, 4096);
		byte* b = (byte*)NativeMemory.AlignedAlloc((nuint)size, 4096);
		try
		{
			new Span<byte>(a, (int)size).Fill(1);
			new Span<byte>(b, (int)size).Fill(2);
			long chunk = size / threads & ~4095L;

			// Ogni passata su tutto il buffer è una misura; si prende la mediana.
			List<double> Run(string label, Action<long, long> body)
			{
				progress("RAM: " + label + "…");
				ParallelOptions po = new ParallelOptions { MaxDegreeOfParallelism = threads };
				Parallel.For(0, threads, po, (int t) => body(t * chunk, chunk));
				List<double> rates = new List<double>();
				Stopwatch total = Stopwatch.StartNew();
				while ((total.Elapsed.TotalSeconds < 1.5 || rates.Count < 5) && !ct.IsCancellationRequested)
				{
					long t0 = Stopwatch.GetTimestamp();
					Parallel.For(0, threads, po, (int t) => body(t * chunk, chunk));
					double sec = Stopwatch.GetElapsedTime(t0).TotalSeconds;
					rates.Add(chunk * threads / sec / 1e9);
				}
				return rates;
			}

			List<double> read = Run("velocità di lettura", (long off, long len) =>
			{
				Span<Vector<long>> v = MemoryMarshal.Cast<byte, Vector<long>>(new Span<byte>(a + off, (int)len));
				Vector<long> s0 = Vector<long>.Zero, s1 = s0, s2 = s0, s3 = s0;
				int n = v.Length & ~3;
				for (int i = 0; i < n; i += 4)
				{
					s0 += v[i];
					s1 += v[i + 1];
					s2 += v[i + 2];
					s3 += v[i + 3];
				}
				if ((s0 + s1 + s2 + s3)[0] == 42)
				{
					Console.Write("");
				}
			});
			List<double> write = Run("velocità di scrittura", (long off, long len) => new Span<byte>(a + off, (int)len).Fill(7));
			List<double> copy = Run("velocità di copia", (long off, long len) => Buffer.MemoryCopy(a + off, b + off, len, len));
			progress("RAM: latenza…");
			List<double> lat = Latency(ct);
			double spread = (BenchStat.Spread(read) + BenchStat.Spread(write) + BenchStat.Spread(copy) + BenchStat.Spread(lat)) / 4.0;
			return new RamResult(BenchStat.Median(read), BenchStat.Median(write), BenchStat.Median(copy), BenchStat.Median(lat), spread);
		}
		finally
		{
			NativeMemory.AlignedFree(a);
			NativeMemory.AlignedFree(b);
		}
	}

	// Salti casuali dipendenti su 128 MB: tempo di risposta della RAM (più basso è meglio).
	private static List<double> Latency(CancellationToken ct)
	{
		int n = 32 * 1024 * 1024;
		int[] next = new int[n];
		for (int i = 0; i < n; i++)
		{
			next[i] = i;
		}
		Random rnd = new Random(12345);
		for (int i = n - 1; i > 0; i--)
		{
			int j = rnd.Next(i);
			(next[i], next[j]) = (next[j], next[i]);
		}
		int p = 0;
		for (int i = 0; i < 1_000_000; i++)
		{
			p = next[p];
		}
		List<double> ns = new List<double>();
		const int steps = 2_000_000;
		for (int r = 0; r < 7 && !ct.IsCancellationRequested; r++)
		{
			long t0 = Stopwatch.GetTimestamp();
			for (int i = 0; i < steps; i++)
			{
				p = next[p];
			}
			ns.Add(Stopwatch.GetElapsedTime(t0).TotalMilliseconds * 1e6 / steps);
		}
		GC.KeepAlive(p);
		return ns;
	}

	// ---------------- GPU ----------------

	// 16 catene indipendenti di mad su float4: 128 operazioni per giro, per thread.
	private const string Shader = @"
RWStructuredBuffer<float> outBuf : register(u0);
cbuffer C : register(b0) { float k; uint iters; uint pad0; uint pad1; };
[numthreads(256,1,1)]
void main(uint3 id : SV_DispatchThreadID)
{
    float4 v = float4(id.x * 1e-7, 1e-4, 2e-4, 3e-4);
    float4 a0 = v + 0.1, a1 = v + 0.2, a2 = v + 0.3, a3 = v + 0.4;
    float4 a4 = v + 0.5, a5 = v + 0.6, a6 = v + 0.7, a7 = v + 0.8;
    float4 a8 = v + 0.9, a9 = v + 1.0, a10 = v + 1.1, a11 = v + 1.2;
    float4 a12 = v + 1.3, a13 = v + 1.4, a14 = v + 1.5, a15 = v + 1.6;
    [loop] for (uint i = 0; i < iters; i++)
    {
        a0 = mad(a0, k, v); a1 = mad(a1, k, v); a2 = mad(a2, k, v); a3 = mad(a3, k, v);
        a4 = mad(a4, k, v); a5 = mad(a5, k, v); a6 = mad(a6, k, v); a7 = mad(a7, k, v);
        a8 = mad(a8, k, v); a9 = mad(a9, k, v); a10 = mad(a10, k, v); a11 = mad(a11, k, v);
        a12 = mad(a12, k, v); a13 = mad(a13, k, v); a14 = mad(a14, k, v); a15 = mad(a15, k, v);
    }
    float4 t = a0 + a1 + a2 + a3 + a4 + a5 + a6 + a7 + a8 + a9 + a10 + a11 + a12 + a13 + a14 + a15;
    outBuf[id.x] = dot(t, float4(1, 1, 1, 1));
}";

	private const int ShaderFlopsPerIter = 128;

	// Ogni thread copia 4 blocchi da 16 byte, distanziati in modo che gli accessi siano contigui.
	private const string CopyShader = @"
ByteAddressBuffer src : register(t0);
RWByteAddressBuffer dst : register(u0);
[numthreads(256,1,1)]
void main(uint3 id : SV_DispatchThreadID)
{
    uint total = 4194304;
    [unroll] for (uint k = 0; k < 4; k++)
    {
        uint a = (id.x + k * total) * 16;
        dst.Store4(a, src.Load4(a));
    }
}";

	[StructLayout(LayoutKind.Sequential)]
	private struct Cb
	{
		public float K;

		public uint Iters;

		public uint Pad0;

		public uint Pad1;
	}

	public static List<GpuResult> RunGpus(Action<string> progress, CancellationToken ct)
	{
		List<GpuResult> results = new List<GpuResult>();
		ReadOnlyMemory<byte> bytecode;
		try
		{
			bytecode = Compiler.Compile(Shader, "main", "bench.hlsl", "cs_5_0");
		}
		catch (Exception ex)
		{
			results.Add(new GpuResult("GPU", 0, 0, "Compilazione dello shader non riuscita: " + ex.Message));
			return results;
		}
		using IDXGIFactory1 factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
		for (uint i = 0; factory.EnumAdapters1(i, out IDXGIAdapter1 adapter).Success; i++)
		{
			using (adapter)
			{
				AdapterDescription1 desc = adapter.Description1;
				if ((desc.Flags & AdapterFlags.Software) != 0 || desc.VendorId == 0x1414)
				{
					continue;
				}
				string name = desc.Description.Replace("(TM)", "").Trim();
				progress("GPU: test di " + name + "…");
				try
				{
					results.Add(RunOneGpu(adapter, name, bytecode, ct));
				}
				catch (Exception ex)
				{
					results.Add(new GpuResult(name, 0, 0, ex.Message));
				}
			}
		}
		return results;
	}

	private static GpuResult RunOneGpu(IDXGIAdapter1 adapter, string name, ReadOnlyMemory<byte> bytecode, CancellationToken ct)
	{
		D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.None, new FeatureLevel[] { FeatureLevel.Level_11_0 }, out ID3D11Device? device, out ID3D11DeviceContext? ctx).CheckError();
		using (device)
		using (ctx)
		{
			const uint threadsPerGroup = 256;
			const uint maxGroups = 32768; // limite D3D11: 65535 gruppi per lancio
			const uint iters = 2048;
			using ID3D11ComputeShader cs = device!.CreateComputeShader(bytecode.Span);
			using ID3D11Buffer outBuf = device.CreateBuffer(new BufferDescription(maxGroups * threadsPerGroup * 4, BindFlags.UnorderedAccess, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 4));
			using ID3D11UnorderedAccessView uav = device.CreateUnorderedAccessView(outBuf, new UnorderedAccessViewDescription(outBuf, Format.Unknown, 0, maxGroups * threadsPerGroup));
			using ID3D11Buffer cb = device.CreateBuffer(new Cb[] { new Cb { K = 0.9999f, Iters = iters } }, BindFlags.ConstantBuffer);
			using ID3D11Query evt = device.CreateQuery(new QueryDescription(QueryType.Event));
			ctx!.CSSetShader(cs);
			ctx.CSSetUnorderedAccessView(0, uav);
			ctx.CSSetConstantBuffer(0, cb);

			void Wait()
			{
				ctx.End(evt);
				ctx.Flush();
				while (ctx.GetData(evt, IntPtr.Zero, 0, AsyncGetDataFlags.None).Code == 1)
				{
					Thread.Yield();
				}
			}

			double Timed(Action submit)
			{
				long t0 = Stopwatch.GetTimestamp();
				submit();
				Wait();
				return Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
			}

			// Taratura: si parte con pochi gruppi (sicuro anche per schede deboli, niente blocchi
			// del driver) e si raddoppia finché un lancio dura almeno 20 ms.
			uint groups = 64;
			double ms = 0;
			while (true)
			{
				uint g = groups;
				Timed(() => ctx.Dispatch(g, 1, 1));
				ms = Timed(() => ctx.Dispatch(g, 1, 1));
				if (ms >= 20 || groups >= maxGroups || ct.IsCancellationRequested)
				{
					break;
				}
				groups *= 2;
			}
			double flopsPerDispatch = (double)groups * threadsPerGroup * iters * ShaderFlopsPerIter;
			int batch = Math.Max(1, (int)Math.Round(100 / Math.Max(ms, 0.1)));

			void WaitFor(ID3D11Query q)
			{
				while (ctx.GetData(q, IntPtr.Zero, 0, AsyncGetDataFlags.None).Code == 1)
				{
					Thread.Yield();
				}
			}

			// La scheda riceve sempre il lotto successivo prima di finire quello in corso, così non
			// resta mai ferma (altrimenti abbassa le frequenze e la misura oscilla). Ogni misura è il
			// tempo tra la fine di un lotto e la fine del successivo (circa 150 ms).
			List<double> Windows(Action one, double perOp, double warmSec, double sec)
			{
				void Submit()
				{
					for (int b = 0; b < batch; b++)
					{
						one();
					}
				}
				Stopwatch total = Stopwatch.StartNew();
				double last = 0;
				while ((total.Elapsed.TotalSeconds < warmSec || last == 0) && !ct.IsCancellationRequested)
				{
					last = Timed(Submit);
				}
				batch = Math.Max(1, (int)Math.Round(batch * 150.0 / Math.Max(last, 0.1)));
				List<double> rates = new List<double>();
				Queue<ID3D11Query> pending = new Queue<ID3D11Query>();
				try
				{
					for (int i = 0; i < 2; i++)
					{
						Submit();
						ID3D11Query q = device.CreateQuery(new QueryDescription(QueryType.Event));
						ctx.End(q);
						pending.Enqueue(q);
					}
					ctx.Flush();
					using (ID3D11Query first = pending.Dequeue())
					{
						WaitFor(first);
					}
					long prev = Stopwatch.GetTimestamp();
					total.Restart();
					while ((total.Elapsed.TotalSeconds < sec || rates.Count < 5) && !ct.IsCancellationRequested)
					{
						Submit();
						ID3D11Query q = device.CreateQuery(new QueryDescription(QueryType.Event));
						ctx.End(q);
						ctx.Flush();
						pending.Enqueue(q);
						using (ID3D11Query done = pending.Dequeue())
						{
							WaitFor(done);
						}
						long now = Stopwatch.GetTimestamp();
						rates.Add(batch * perOp / Stopwatch.GetElapsedTime(prev, now).TotalSeconds);
						prev = now;
					}
				}
				finally
				{
					while (pending.Count > 0)
					{
						using ID3D11Query q = pending.Dequeue();
						WaitFor(q);
					}
				}
				// La prima misura parte a lotto già avviato: non è affidabile.
				if (rates.Count > 5)
				{
					rates.RemoveAt(0);
				}
				return rates;
			}

			// Riscaldamento di 1 s: la scheda sale alla frequenza massima prima di misurare.
			List<double> flops = Windows(() => ctx.Dispatch(groups, 1, 1), flopsPerDispatch, 1.0, 2.0);
			ctx.CSSetShader(null);

			// Velocità della memoria video: copia fatta dagli shader (come nei giochi), non dal motore
			// di copia DMA, che su molte schede è più lento e molto irregolare.
			const uint size = 256u << 20;
			const uint copyThreads = size / 64;
			using ID3D11ComputeShader copyCs = device.CreateComputeShader(Compiler.Compile(CopyShader, "main", "copy.hlsl", "cs_5_0").Span);
			using ID3D11Buffer src = device.CreateBuffer(new BufferDescription(size, BindFlags.ShaderResource | BindFlags.UnorderedAccess, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferAllowRawViews, 0));
			using ID3D11Buffer dst = device.CreateBuffer(new BufferDescription(size, BindFlags.UnorderedAccess, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferAllowRawViews, 0));
			using ID3D11ShaderResourceView srcView = device.CreateShaderResourceView(src, new ShaderResourceViewDescription(src, Format.R32_Typeless, 0, size / 4, BufferExtendedShaderResourceViewFlags.Raw));
			using ID3D11UnorderedAccessView dstView = device.CreateUnorderedAccessView(dst, new UnorderedAccessViewDescription(dst, Format.R32_Typeless, 0, size / 4, BufferUnorderedAccessViewFlags.Raw));
			ctx.CSSetShader(copyCs);
			ctx.CSSetShaderResource(0, srcView);
			ctx.CSSetUnorderedAccessView(0, dstView);
			const uint copyGroups = copyThreads / 256;
			double copyMs = Timed(() => ctx.Dispatch(copyGroups, 1, 1));
			copyMs = Timed(() => ctx.Dispatch(copyGroups, 1, 1));
			batch = Math.Max(1, (int)Math.Round(100 / Math.Max(copyMs, 0.1)));
			// Ogni copia legge e scrive "size" byte.
			List<double> bw = Windows(() => ctx.Dispatch(copyGroups, 1, 1), 2.0 * size, 1.0, 2.0);
			ctx.CSSetShader(null);
			double spread = (BenchStat.Spread(flops) + BenchStat.Spread(bw)) / 2.0;
			return new GpuResult(name, BenchStat.Median(flops) / 1e12, BenchStat.Median(bw) / 1e9, null, spread);
		}
	}

	// ---------------- DISCHI ----------------

	private unsafe delegate void IoOp(SafeFileHandle h, byte* buf, long index, Random rnd);

	private const FileOptions NoBuffering = (FileOptions)0x20000000;

	// Esegue op() da più thread (ognuno con il proprio handle = più richieste contemporanee)
	// finché passano minSec secondi o si raggiungono maxOps operazioni.
	private static unsafe (double OpsPerSec, double Spread) IoTest(string path, int threads, int bufSize, byte* template, double minSec, long maxOps, IoOp op, CancellationToken ct)
	{
		long next = -1;
		long done = 0;
		int stop = 0;
		long lastEnd = 0;
		Thread[] ws = new Thread[threads];
		using CountdownEvent ready = new CountdownEvent(threads);
		using ManualResetEventSlim go = new ManualResetEventSlim();
		Exception? error = null;
		for (int t = 0; t < threads; t++)
		{
			int id = t;
			ws[t] = new Thread(() =>
			{
				byte* buf = (byte*)NativeMemory.AlignedAlloc((nuint)bufSize, 4096);
				SafeFileHandle? h = null;
				try
				{
					new Span<byte>(template, bufSize).CopyTo(new Span<byte>(buf, bufSize));
					h = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, FileOptions.WriteThrough | NoBuffering);
					Random rnd = new Random(id * 31 + 7);
					ready.Signal();
					go.Wait();
					while (Volatile.Read(ref stop) == 0)
					{
						long idx = Interlocked.Increment(ref next);
						if (idx >= maxOps)
						{
							break;
						}
						op(h, buf, idx, rnd);
						Interlocked.Increment(ref done);
					}
					// Fine reale del lavoro di questo thread (non quando il controllo se ne accorge).
					long end = Stopwatch.GetTimestamp();
					long seen;
					while ((seen = Interlocked.Read(ref lastEnd)) < end && Interlocked.CompareExchange(ref lastEnd, end, seen) != seen)
					{
					}
				}
				catch (Exception ex)
				{
					error = ex;
					if (ready.CurrentCount > 0)
					{
						try
						{
							ready.Signal();
						}
						catch
						{
						}
					}
				}
				finally
				{
					h?.Dispose();
					NativeMemory.AlignedFree(buf);
				}
			})
			{
				IsBackground = true
			};
			ws[t].Start();
		}
		ready.Wait();
		long start = Stopwatch.GetTimestamp();
		Stopwatch sw = Stopwatch.StartNew();
		go.Set();
		List<double> rates = new List<double>();
		long prevDone = 0;
		double prevT = 0;
		while (!ct.IsCancellationRequested && error == null)
		{
			for (int k = 0; k < 10 && Interlocked.Read(ref next) < maxOps && !ct.IsCancellationRequested; k++)
			{
				Thread.Sleep(25);
			}
			long d = Interlocked.Read(ref done);
			double t = sw.Elapsed.TotalSeconds;
			rates.Add((d - prevDone) / (t - prevT));
			prevDone = d;
			prevT = t;
			if (t >= minSec || Interlocked.Read(ref next) >= maxOps)
			{
				break;
			}
		}
		Volatile.Write(ref stop, 1);
		foreach (Thread w in ws)
		{
			w.Join();
		}
		double elapsed = Stopwatch.GetElapsedTime(start, Math.Max(lastEnd, start + 1)).TotalSeconds;
		if (error != null)
		{
			throw error;
		}
		// L'ultima finestra può essere parziale: non conta per la variazione.
		if (rates.Count > 3)
		{
			rates.RemoveAt(rates.Count - 1);
		}
		return (Interlocked.Read(ref done) / elapsed, BenchStat.Spread(rates));
	}

	public static unsafe DiskBenchResult RunDisk(string letter, Action<string> progress, CancellationToken ct)
	{
		string root = letter.TrimEnd(':', '\\') + ":\\";
		string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
		string dir = string.Equals(root, sysRoot, StringComparison.OrdinalIgnoreCase) ? Path.GetTempPath() : root;
		DriveInfo drive = new DriveInfo(root);
		if (!drive.IsReady)
		{
			throw new InvalidOperationException("Unità " + letter + ": non trovata o scollegata.");
		}
		long free = drive.AvailableFreeSpace;
		long size = (free > 8L << 30) ? (1L << 30) : ((free > 1L << 30) ? (256L << 20) : 0);
		if (size == 0)
		{
			throw new InvalidOperationException("Spazio libero insufficiente sul disco (serve almeno 1 GB).");
		}
		string path = Path.Combine(dir, "TurboPC-benchmark.tmp");
		const int block = 1 << 20;
		long blocks = size / block;
		long blocks4k = size / 4096;
		byte* buf = (byte*)NativeMemory.AlignedAlloc(block, 4096);
		try
		{
			// Dati casuali: i dischi che comprimono non possono "barare".
			new Random(4242).NextBytes(new Span<byte>(buf, block));
			using SafeFileHandle h = File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, FileOptions.WriteThrough | NoBuffering | FileOptions.DeleteOnClose, size);
			// Preparazione (come CrystalDiskMark): il file viene scritto tutto una volta, così le
			// misure successive non risentono dell'allungamento del file da parte di Windows.
			progress($"Disco {letter}: preparazione del file di prova…");
			for (long off = 0; off < size && !ct.IsCancellationRequested; off += block)
			{
				RandomAccess.Write(h, new ReadOnlySpan<byte>(buf, block), off);
			}
			if (ct.IsCancellationRequested)
			{
				return new DiskBenchResult(letter, 0, 0, 0, 0, 0, 0, 0, 0, 0);
			}

			progress($"Disco {letter}: scrittura sequenziale…");
			var sw = IoTest(path, 8, block, buf, 1.5, blocks * 3, (SafeFileHandle fh, byte* b, long i, Random _) => RandomAccess.Write(fh, new ReadOnlySpan<byte>(b, block), i % blocks * block), ct);
			progress($"Disco {letter}: lettura sequenziale…");
			var sr = IoTest(path, 8, block, buf, 2.0, long.MaxValue, (SafeFileHandle fh, byte* b, long i, Random _) => RandomAccess.Read(fh, new Span<byte>(b, block), i % blocks * block), ct);
			progress($"Disco {letter}: lettura casuale 4K (1 richiesta alla volta)…");
			var r1 = IoTest(path, 1, 4096, buf, 3.0, long.MaxValue, (SafeFileHandle fh, byte* b, long _, Random r) => RandomAccess.Read(fh, new Span<byte>(b, 4096), r.NextInt64(blocks4k) * 4096), ct);
			progress($"Disco {letter}: lettura casuale 4K (16 richieste insieme)…");
			var rq = IoTest(path, 16, 4096, buf, 3.0, long.MaxValue, (SafeFileHandle fh, byte* b, long _, Random r) => RandomAccess.Read(fh, new Span<byte>(b, 4096), r.NextInt64(blocks4k) * 4096), ct);
			progress($"Disco {letter}: scrittura casuale 4K…");
			var w1 = IoTest(path, 1, 4096, buf, 3.0, long.MaxValue, (SafeFileHandle fh, byte* b, long _, Random r) => RandomAccess.Write(fh, new ReadOnlySpan<byte>(b, 4096), r.NextInt64(blocks4k) * 4096), ct);
			double spread = (sr.Spread + r1.Spread + rq.Spread) / 3.0;
			return new DiskBenchResult(letter, sr.OpsPerSec * block / 1e6, sw.OpsPerSec * block / 1e6, r1.OpsPerSec * 4096 / 1e6, r1.OpsPerSec, rq.OpsPerSec * 4096 / 1e6, rq.OpsPerSec, w1.OpsPerSec * 4096 / 1e6, w1.OpsPerSec, spread);
		}
		finally
		{
			NativeMemory.AlignedFree(buf);
			try
			{
				File.Delete(path);
			}
			catch
			{
			}
		}
	}

	// ---------------- STRESS TEST ----------------

	// Carico continuo su tutti i thread (calcolo vettoriale + interi): ogni giro completato
	// incrementa il contatore, così si vede se col calore il processore rallenta.
	public static Thread[] StartCpuStress(CancellationToken ct, Action addRound)
	{
		int threads = Environment.ProcessorCount;
		Thread[] ws = new Thread[threads];
		for (int t = 0; t < threads; t++)
		{
			int id = t;
			ws[t] = new Thread(() =>
			{
				CpuState s = new CpuState(id + 1);
				long sink = 0;
				while (!ct.IsCancellationRequested)
				{
					sink += CpuFpKernel(s, CpuFpLen * 100);
					sink += CpuIntKernel(s, 200_000);
					addRound();
				}
				GC.KeepAlive(sink);
			})
			{
				IsBackground = true,
				// Sotto la priorità normale: il PC resta usabile e l'interfaccia reattiva.
				Priority = ThreadPriority.BelowNormal
			};
			ws[t].Start();
		}
		return ws;
	}

	private static IDXGIAdapter1? PickMainAdapter(IDXGIFactory1 factory)
	{
		IDXGIAdapter1? chosen = null;
		ulong bestMem = 0;
		for (uint i = 0; factory.EnumAdapters1(i, out IDXGIAdapter1 a).Success; i++)
		{
			AdapterDescription1 d = a.Description1;
			ulong mem = (ulong)(nuint)d.DedicatedVideoMemory;
			if ((d.Flags & AdapterFlags.Software) != 0 || d.VendorId == 0x1414 || (chosen != null && mem <= bestMem))
			{
				a.Dispose();
				continue;
			}
			chosen?.Dispose();
			chosen = a;
			bestMem = mem;
		}
		return chosen;
	}

	// Nome della scheda video più potente (quella usata dallo stress test).
	public static string? MainGpuName()
	{
		try
		{
			using IDXGIFactory1 factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
			using IDXGIAdapter1? a = PickMainAdapter(factory);
			return a?.Description1.Description.Replace("(TM)", "").Trim();
		}
		catch
		{
			return null;
		}
	}

	// Carico grafico per lo stress test: un'immagine 3D disegnata di continuo (come un gioco
	// pesante o FurMark) con calcoli e letture di texture. Porta la scheda vicino al suo limite
	// di consumo, che è quello che mette alla prova alimentatore e raffreddamento.
	private const string StressVs = "float4 main(uint id : SV_VertexID) : SV_Position { float2 uv = float2((id << 1) & 2, id & 2); return float4(uv * float2(2, -2) + float2(-1, 1), 0, 1); }";

	private const string StressPs = @"
Texture2D tex : register(t0);
SamplerState smp : register(s0);
cbuffer C : register(b0) { float t; uint loops; uint p0; uint p1; };
float4 main(float4 pos : SV_Position) : SV_Target
{
    float2 uv = pos.xy / 1024.0;
    float4 acc = 0;
    float4 a = float4(uv, t, 1);
    [loop] for (uint i = 0; i < loops; i++)
    {
        float4 s = tex.SampleLevel(smp, uv + a.xy * 0.001, 0);
        a = mad(a, 0.9999, s * 0.001);
        acc += a * s;
        uv = uv * 1.0001 + s.zw * 0.01;
        a = mad(a, 1.0001, acc * 0.0001);
        a = mad(a, 0.9998, s);
        a = mad(a, 0.9997, acc * 0.0002);
    }
    return acc;
}";

	// Tiene la scheda video più potente al massimo finché ct non viene annullato.
	// report(valore) viene chiamato circa ogni secondo con la velocità di disegno (unità relative,
	// servono solo a vedere se col tempo cala). Blocca: va eseguito in un Task.
	public static unsafe void RunGpuStress(CancellationToken ct, Action<double> report)
	{
		using IDXGIFactory1 factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
		using IDXGIAdapter1? chosen = PickMainAdapter(factory);
		if (chosen == null)
		{
			throw new InvalidOperationException("Nessuna scheda video trovata.");
		}
		D3D11.D3D11CreateDevice(chosen, DriverType.Unknown, DeviceCreationFlags.None, new FeatureLevel[] { FeatureLevel.Level_11_0 }, out ID3D11Device? device, out ID3D11DeviceContext? ctx).CheckError();
		using (device)
		using (ctx)
		{
			using ID3D11VertexShader vs = device!.CreateVertexShader(Compiler.Compile(StressVs, "main", "stress_vs.hlsl", "vs_5_0").Span);
			using ID3D11PixelShader ps = device.CreatePixelShader(Compiler.Compile(StressPs, "main", "stress_ps.hlsl", "ps_5_0").Span);
			ushort[] data = new ushort[1024 * 1024 * 4];
			Random rnd = new Random(1);
			for (int i = 0; i < data.Length; i++)
			{
				data[i] = (ushort)rnd.Next(0x3000, 0x3C00);
			}
			ID3D11Texture2D tex;
			fixed (ushort* pd = data)
			{
				tex = device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, 1024, 1024, 1, 1, BindFlags.ShaderResource), new SubresourceData((IntPtr)pd, 1024 * 8));
			}
			using (tex)
			using (ID3D11ShaderResourceView srv = device.CreateShaderResourceView(tex))
			using (ID3D11SamplerState smp = device.CreateSamplerState(SamplerDescription.LinearWrap))
			using (ID3D11Buffer cb = device.CreateBuffer(new Cb[] { new Cb { K = 0.5f, Iters = 64 } }, BindFlags.ConstantBuffer))
			{
				ctx!.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
				ctx.VSSetShader(vs);
				ctx.PSSetShader(ps);
				ctx.PSSetShaderResource(0, srv);
				ctx.PSSetSampler(0, smp);
				ctx.PSSetConstantBuffer(0, cb);

				void WaitFor(ID3D11Query q)
				{
					while (ctx.GetData(q, IntPtr.Zero, 0, AsyncGetDataFlags.None).Code == 1)
					{
						Thread.Yield();
					}
				}

				// Risoluzione adatta alla scheda: ogni disegno deve durare pochi millisecondi,
				// così anche una scheda debole non fa scattare il blocco del driver.
				(uint W, uint H)[] sizes = { (1280, 720), (1920, 1080), (2560, 1440), (3840, 2160) };
				ID3D11Texture2D? rt = null;
				ID3D11RenderTargetView? rtv = null;
				double drawMs = 0;
				(uint W, uint H) size = sizes[0];
				try
				{
					foreach ((uint W, uint H) s in sizes)
					{
						rtv?.Dispose();
						rt?.Dispose();
						rt = device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, s.W, s.H, 1, 1, BindFlags.RenderTarget));
						rtv = device.CreateRenderTargetView(rt);
						ctx.OMSetRenderTargets(rtv);
						ctx.RSSetViewport(new Vortice.Mathematics.Viewport(s.W, s.H));
						size = s;
						using ID3D11Query q = device.CreateQuery(new QueryDescription(QueryType.Event));
						ctx.Draw(3, 0);
						ctx.End(q);
						ctx.Flush();
						WaitFor(q);
						long t0 = Stopwatch.GetTimestamp();
						ctx.Draw(3, 0);
						ctx.End(q);
						ctx.Flush();
						WaitFor(q);
						drawMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
						if (drawMs > 6 || ct.IsCancellationRequested)
						{
							break;
						}
					}
					int batch = Math.Max(1, (int)Math.Round(30 / Math.Max(drawMs, 0.5)));
					double pixelsPerBatch = (double)size.W * size.H * batch;

					// Il thread che "alimenta" la scheda ha priorità alta: con il processore al 100%
					// la scheda altrimenti resterebbe a tratti senza lavoro.
					ThreadPriority oldPriority = Thread.CurrentThread.Priority;
					Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
					Queue<ID3D11Query> pending = new Queue<ID3D11Query>();
					long windowStart = Stopwatch.GetTimestamp();
					int batchesInWindow = 0;
					try
					{
						while (!ct.IsCancellationRequested)
						{
							for (int k = 0; k < batch; k++)
							{
								ctx.Draw(3, 0);
							}
							ID3D11Query q = device.CreateQuery(new QueryDescription(QueryType.Event));
							ctx.End(q);
							ctx.Flush();
							pending.Enqueue(q);
							if (pending.Count >= 3)
							{
								using ID3D11Query done = pending.Dequeue();
								WaitFor(done);
								batchesInWindow++;
							}
							double sec = Stopwatch.GetElapsedTime(windowStart).TotalSeconds;
							if (sec >= 1.0)
							{
								report(batchesInWindow * pixelsPerBatch / sec / 1e9);
								batchesInWindow = 0;
								windowStart = Stopwatch.GetTimestamp();
							}
						}
					}
					finally
					{
						while (pending.Count > 0)
						{
							using ID3D11Query q = pending.Dequeue();
							WaitFor(q);
						}
						Thread.CurrentThread.Priority = oldPriority;
					}
				}
				finally
				{
					ctx.OMSetRenderTargets((ID3D11RenderTargetView?)null);
					rtv?.Dispose();
					rt?.Dispose();
				}
			}
		}
	}
}

// Segnaposto scritto durante lo stress test: se al riavvio di TurboPC esiste ancora, il test
// non è finito normalmente (PC spento, riavviato o bloccato).
public class StressMarkerData
{
	public DateTime Start { get; set; }

	public DateTime Updated { get; set; }

	public int Minutes { get; set; }

	public bool Cpu { get; set; }

	public bool Gpu { get; set; }

	public double ElapsedSec { get; set; }

	public double? CpuMhz { get; set; }

	public double? AcpiTemp { get; set; }

	public double? GpuTemp { get; set; }

	public double? GpuWatt { get; set; }

	public double? SsdTemp { get; set; }
}

public record StressInterruption(StressMarkerData Data, bool Rebooted, bool PowerLoss);

public static class StressMarker
{
	// true mentre questo processo sta eseguendo il test (il file è "suo", non un residuo).
	public static bool Running { get; set; }

	private static string FilePath => Path.Combine(History.DataDir, "stress-in-corso.json");

	public static void Write(StressMarkerData d)
	{
		try
		{
			d.Updated = DateTime.Now;
			File.WriteAllText(FilePath, System.Text.Json.JsonSerializer.Serialize(d));
		}
		catch
		{
		}
	}

	public static void Clear()
	{
		try
		{
			File.Delete(FilePath);
		}
		catch
		{
		}
	}

	public static StressInterruption? Interrupted()
	{
		if (Running || !File.Exists(FilePath))
		{
			return null;
		}
		try
		{
			StressMarkerData? d = System.Text.Json.JsonSerializer.Deserialize<StressMarkerData>(File.ReadAllText(FilePath));
			if (d == null)
			{
				return null;
			}
			DateTime boot = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
			bool rebooted = boot > d.Start;
			bool power = false;
			try
			{
				string since = (d.Updated > d.Start ? d.Updated.AddMinutes(-1) : d.Start).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.000Z");
				EventLogQuery q = new EventLogQuery("System", PathType.LogName, "*[System[(EventID=41 or EventID=6008) and TimeCreated[@SystemTime>='" + since + "']]]");
				using EventLogReader r = new EventLogReader(q);
				using EventRecord? e = r.ReadEvent();
				power = e != null;
			}
			catch
			{
			}
			return new StressInterruption(d, rebooted, power);
		}
		catch
		{
			return null;
		}
	}
}
