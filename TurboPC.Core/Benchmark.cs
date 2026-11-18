using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace TurboPC.Core;

public record CpuResult(double Single, double Multi, int Threads);

public record RamResult(double ReadGBs, double WriteGBs, double CopyGBs, double LatencyNs);

public record GpuResult(string Name, double Tflops, double BandwidthGBs, string? Error);

public record DiskBenchResult(string Volume, double SeqReadMBs, double SeqWriteMBs, double Rnd4kReadMBs, double Rnd4kReadIops, double Rnd4kQdReadMBs, double Rnd4kQdReadIops, double Rnd4kWriteMBs, double Rnd4kWriteIops);

public static class Benchmark
{
	// Punteggio: 1000 = un AMD Ryzen 9 9900X in single-core (media geometrica di tre prove).
	// Valori misurati su quel processore: interi/rami, calcolo vettoriale, accessi in memoria (al secondo, un core).
	private const double RefIntOps = 321_000_000.0;
	private const double RefFpOps = 24_040_000_000.0;
	private const double RefMemOps = 440_000_000.0;

	public const string CpuRefName = "AMD Ryzen 9 9900X";

	// Punteggio multi-core dello stesso Ryzen 9 9900X (12 core / 24 thread).
	public const double CpuRefMulti = 10_900.0;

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

	// ---------------- CPU ----------------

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
			Random r = new Random(seed);
			r.NextBytes(Buf);
			for (int i = 0; i < CpuFpLen; i++)
			{
				A[i] = 0.5f + (float)r.NextDouble() * 0.5f;
				B[i] = (float)r.NextDouble() * 1e-3f;
			}
			// Ciclo unico casuale su 4 MB: ogni lettura dipende dalla precedente.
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

	private static double MeasureOps(Func<CpuState, long, long> kernel, long chunk, int threads, double seconds, CancellationToken ct)
	{
		long total = 0;
		long sink = 0;
		using CountdownEvent ready = new CountdownEvent(threads);
		using ManualResetEventSlim go = new ManualResetEventSlim();
		Stopwatch sw = new Stopwatch();
		Thread[] workers = new Thread[threads];
		for (int t = 0; t < threads; t++)
		{
			int id = t;
			workers[t] = new Thread(() =>
			{
				CpuState s = new CpuState(id + 1);
				kernel(s, chunk); // riscaldamento
				ready.Signal();
				go.Wait();
				long local = 0;
				long done = 0;
				while (sw.Elapsed.TotalSeconds < seconds && !ct.IsCancellationRequested)
				{
					local += kernel(s, chunk);
					done += chunk;
				}
				Interlocked.Add(ref total, done);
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
		sw.Start();
		go.Set();
		foreach (Thread w in workers)
		{
			w.Join();
		}
		GC.KeepAlive(sink);
		return total / sw.Elapsed.TotalSeconds;
	}

	private static double CpuScore(int threads, double seconds, CancellationToken ct)
	{
		double i = MeasureOps(CpuIntKernel, 1_000_000, threads, seconds, ct) / RefIntOps;
		double f = MeasureOps(CpuFpKernel, CpuFpLen * 200, threads, seconds, ct) / RefFpOps;
		double m = MeasureOps(CpuMemKernel, 400_000, threads, seconds, ct) / RefMemOps;
		return Math.Cbrt(i * f * m) * 1000.0;
	}

	public static CpuResult RunCpu(Action<string> progress, CancellationToken ct)
	{
		progress("CPU: test single-core (un solo core)…");
		double single = CpuScore(1, 1.2, ct);
		int threads = Environment.ProcessorCount;
		progress($"CPU: test multi-core ({threads} thread)…");
		double multi = CpuScore(threads, 1.5, ct);
		return new CpuResult(single, multi, threads);
	}

	// ---------------- RAM ----------------

	public static unsafe RamResult RunRam(Action<string> progress, CancellationToken ct)
	{
		long avail = SystemInfo.GetMemory().Available;
		long size = (avail > 3L << 30) ? (512L << 20) : (128L << 20);
		int threads = Math.Max(1, Environment.ProcessorCount / 2);
		byte* a = (byte*)NativeMemory.AlignedAlloc((nuint)size, 4096);
		byte* b = (byte*)NativeMemory.AlignedAlloc((nuint)size, 4096);
		try
		{
			new Span<byte>(a, (int)Math.Min(size, int.MaxValue)).Fill(1);
			new Span<byte>(b, (int)Math.Min(size, int.MaxValue)).Fill(2);
			long chunk = size / threads & ~4095L;

			double Run(string label, Action<long, long> body)
			{
				progress("RAM: " + label + "…");
				long bytes = 0;
				Stopwatch sw = Stopwatch.StartNew();
				while (sw.Elapsed.TotalSeconds < 1.5 && !ct.IsCancellationRequested)
				{
					Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, (int t) => body(t * chunk, chunk));
					bytes += chunk * threads;
				}
				return bytes / sw.Elapsed.TotalSeconds / 1e9;
			}

			double read = Run("velocità di lettura", (long off, long len) =>
			{
				Vector<long> sum = Vector<long>.Zero;
				Span<Vector<long>> v = MemoryMarshal.Cast<byte, Vector<long>>(new Span<byte>(a + off, (int)len));
				for (int i = 0; i < v.Length; i++)
				{
					sum += v[i];
				}
				if (sum[0] == 42)
				{
					Console.Write("");
				}
			});
			double write = Run("velocità di scrittura", (long off, long len) => new Span<byte>(a + off, (int)len).Fill(7));
			double copy = Run("velocità di copia", (long off, long len) => Buffer.MemoryCopy(a + off, b + off, len, len));
			progress("RAM: latenza…");
			double latency = Latency(ct);
			return new RamResult(read, write, copy, latency);
		}
		finally
		{
			NativeMemory.AlignedFree(a);
			NativeMemory.AlignedFree(b);
		}
	}

	private static double Latency(CancellationToken ct)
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
		const int steps = 20_000_000;
		Stopwatch sw = Stopwatch.StartNew();
		for (int i = 0; i < steps; i++)
		{
			p = next[p];
		}
		double ns = sw.Elapsed.TotalMilliseconds * 1e6 / steps;
		GC.KeepAlive(p);
		return ns;
	}

	// ---------------- GPU ----------------

	private const string Shader = @"
RWStructuredBuffer<float> outBuf : register(u0);
cbuffer C : register(b0) { float k; uint iters; uint pad0; uint pad1; };
[numthreads(256,1,1)]
void main(uint3 id : SV_DispatchThreadID)
{
    float4 v = float4(id.x * 1e-7, 1e-4, 2e-4, 3e-4);
    float4 a0 = v + 0.1, a1 = v + 0.2, a2 = v + 0.3, a3 = v + 0.4;
    float4 a4 = v + 0.5, a5 = v + 0.6, a6 = v + 0.7, a7 = v + 0.8;
    [loop] for (uint i = 0; i < iters; i++)
    {
        a0 = a0 * k + v; a1 = a1 * k + v; a2 = a2 * k + v; a3 = a3 * k + v;
        a4 = a4 * k + v; a5 = a5 * k + v; a6 = a6 * k + v; a7 = a7 * k + v;
    }
    outBuf[id.x] = dot(a0 + a1 + a2 + a3 + a4 + a5 + a6 + a7, float4(1, 1, 1, 1));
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
			const uint groups = 16384;
			const uint threadsPerGroup = 256;
			const uint threads = groups * threadsPerGroup;
			const uint iters = 512;
			using ID3D11ComputeShader cs = device!.CreateComputeShader(bytecode.Span);
			using ID3D11Buffer outBuf = device.CreateBuffer(new BufferDescription(threads * 4, BindFlags.UnorderedAccess, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 4));
			using ID3D11UnorderedAccessView uav = device.CreateUnorderedAccessView(outBuf, new UnorderedAccessViewDescription(outBuf, Format.Unknown, 0, threads));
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

			ctx.Dispatch(groups, 1, 1);
			Wait();
			double flopsPerDispatch = (double)threads * iters * 64.0;
			int batch = 1;
			long dispatches = 0;
			Stopwatch total = Stopwatch.StartNew();
			while (total.Elapsed.TotalSeconds < 2.5 && !ct.IsCancellationRequested)
			{
				Stopwatch sw = Stopwatch.StartNew();
				for (int b = 0; b < batch; b++)
				{
					ctx.Dispatch(groups, 1, 1);
				}
				Wait();
				dispatches += batch;
				if (sw.Elapsed.TotalMilliseconds < 100 && batch < 4096)
				{
					batch *= 2;
				}
			}
			double tflops = dispatches * flopsPerDispatch / total.Elapsed.TotalSeconds / 1e12;
			ctx.CSSetShader(null);

			uint size = 256u << 20;
			using ID3D11Buffer src = device.CreateBuffer(new BufferDescription(size, BindFlags.UnorderedAccess, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferAllowRawViews, 0));
			using ID3D11Buffer dst = device.CreateBuffer(new BufferDescription(size, BindFlags.UnorderedAccess, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferAllowRawViews, 0));
			ctx.CopyResource(dst, src);
			Wait();
			batch = 1;
			long copies = 0;
			total.Restart();
			while (total.Elapsed.TotalSeconds < 2.0 && !ct.IsCancellationRequested)
			{
				Stopwatch sw = Stopwatch.StartNew();
				for (int b = 0; b < batch; b++)
				{
					ctx.CopyResource(dst, src);
				}
				Wait();
				copies += batch;
				if (sw.Elapsed.TotalMilliseconds < 100 && batch < 4096)
				{
					batch *= 2;
				}
			}
			double gbs = copies * 2.0 * size / total.Elapsed.TotalSeconds / 1e9;
			return new GpuResult(name, tflops, gbs, null);
		}
	}

	// ---------------- DISCHI ----------------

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
		byte* buf = (byte*)NativeMemory.AlignedAlloc(block, 4096);
		try
		{
			Random.Shared.NextBytes(new Span<byte>(buf, block));
			FileOptions noBuffer = (FileOptions)0x20000000;
			using SafeFileHandle h = File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, FileOptions.WriteThrough | noBuffer | FileOptions.DeleteOnClose, size);
			progress($"Disco {letter}: scrittura sequenziale…");
			Stopwatch sw = Stopwatch.StartNew();
			for (long off = 0; off < size && !ct.IsCancellationRequested; off += block)
			{
				RandomAccess.Write(h, new ReadOnlySpan<byte>(buf, block), off);
			}
			double seqWrite = size / sw.Elapsed.TotalSeconds / 1e6;
			progress($"Disco {letter}: lettura sequenziale…");
			sw.Restart();
			for (long off = 0; off < size && !ct.IsCancellationRequested; off += block)
			{
				RandomAccess.Read(h, new Span<byte>(buf, block), off);
			}
			double seqRead = size / sw.Elapsed.TotalSeconds / 1e6;
			long blocks4k = size / 4096;

			(double MBs, double Iops) Random4k(int threads, bool write, string label)
			{
				progress($"Disco {letter}: {label}…");
				long ops = 0;
				Stopwatch s = Stopwatch.StartNew();
				Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, (int t) =>
				{
					byte* local = (byte*)NativeMemory.AlignedAlloc(4096, 4096);
					SafeFileHandle th = (threads == 1) ? h : File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, FileOptions.WriteThrough | noBuffer);
					try
					{
						new Span<byte>(buf, 4096).CopyTo(new Span<byte>(local, 4096));
						Random r = new Random(t * 31 + 7);
						long n = 0;
						while (s.Elapsed.TotalSeconds < 3.0 && !ct.IsCancellationRequested)
						{
							long off = r.NextInt64(blocks4k) * 4096;
							if (write)
							{
								RandomAccess.Write(th, new ReadOnlySpan<byte>(local, 4096), off);
							}
							else
							{
								RandomAccess.Read(th, new Span<byte>(local, 4096), off);
							}
							n++;
						}
						Interlocked.Add(ref ops, n);
					}
					finally
					{
						NativeMemory.AlignedFree(local);
						if (threads != 1)
						{
							th.Dispose();
						}
					}
				});
				double iops = ops / s.Elapsed.TotalSeconds;
				return (iops * 4096 / 1e6, iops);
			}

			var r1 = Random4k(1, write: false, "lettura casuale 4K (1 richiesta alla volta)");
			var rq = Random4k(16, write: false, "lettura casuale 4K (16 richieste insieme)");
			var w1 = Random4k(1, write: true, "scrittura casuale 4K");
			return new DiskBenchResult(letter, seqRead, seqWrite, r1.MBs, r1.Iops, rq.MBs, rq.Iops, w1.MBs, w1.Iops);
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
}
