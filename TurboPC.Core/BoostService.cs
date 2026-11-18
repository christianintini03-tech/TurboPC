using System.Threading.Tasks;

namespace TurboPC.Core;

public static class BoostService
{
	public static Task<(long Ram, long Disk)> RunAsync(bool cleanTemp)
	{
		return Task.Run(() =>
		{
			long item = MemoryBooster.Boost();
			long num = 0L;
			if (cleanTemp)
			{
				foreach (CleanCategory item2 in Cleaner.BuildCategories())
				{
					if (item2.Key == "temp_user" || item2.Key == "temp_win")
					{
						num += Cleaner.Clean(item2).Freed;
					}
				}
			}
			return (ram: item, disk: num);
		});
	}
}
