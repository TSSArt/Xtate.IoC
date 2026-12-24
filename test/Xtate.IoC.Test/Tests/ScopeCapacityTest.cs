// Copyright © 2019-2026 Sergii Artemenko
// 
// This file is part of the Xtate project. <https://xtate.net/>
// 
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU Affero General Public License as published
// by the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU Affero General Public License for more details.
// 
// You should have received a copy of the GNU Affero General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

#if NET
namespace Xtate.IoC.Test;

/// <summary>The scopes of one provider are alike: the next one is made with the capacity the largest one before it needed.</summary>
[TestClass]
public class ScopeCapacityTest
{
	private const int ServiceCount = 100;

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task ScopeAfterADisposedOne_DoesNotCopyItsServicesWhenItGrows(bool disposeAsync)
	{
		await using var container = Container.Create(static _ => { });
		var factory = container.GetRequiredServiceSync<IServiceScopeFactory>();

		// What is created once per process and per container is created here; this scope is not disposed yet.
		using var warmUp = factory.CreateScope();
		LookUp<object>(warmUp.ServiceProvider, ServiceCount);

		var firstAllocated = LookUpAndMeasure(factory);
		var first = factory.CreateScope();
		LookUp<object>(first.ServiceProvider, ServiceCount);

		if (disposeAsync)
		{
			await first.DisposeAsync();
		}
		else
		{
			first.Dispose();
		}

		var secondAllocated = LookUpAndMeasure(factory);

		Assert.IsLessThan(firstAllocated * 2 / 3, secondAllocated);
	}

	[TestMethod]
	public async Task SmallScope_DoesNotLowerTheCapacityOfTheNextOne()
	{
		await using var container = Container.Create(static _ => { });
		var factory = container.GetRequiredServiceSync<IServiceScopeFactory>();

		using (var large = factory.CreateScope())
		{
			LookUp<object>(large.ServiceProvider, ServiceCount);
		}

		var expected = LookUpAndMeasure(factory);

		factory.CreateScope().Dispose();

		Assert.AreEqual(expected, LookUpAndMeasure(factory), delta: 1024);
	}

	[TestMethod]
	public async Task FirstScopeWithManyServicesOfItsOwn_TakesTheCapacityForThem()
	{
		await using var container = Container.Create(static _ => { });
		var factory = container.GetRequiredServiceSync<IServiceScopeFactory>();

		// Not disposed before the measurement: the provider does not know yet what its scopes need.
		using var warmUp = factory.CreateScope(AddServices);
		using var warmUpEmpty = factory.CreateScope();

		var firstAllocated = Measure(() => factory.CreateScope(AddServices), static _ => { });

		warmUp.Dispose();

		var secondAllocated = Measure(() => factory.CreateScope(AddServices), static _ => { });

		Assert.AreEqual(secondAllocated, firstAllocated, delta: 1024);

		static void AddServices(IServiceCollection services) => Add<object>(services, ServiceCount);
	}

	private static void Add<T>(IServiceCollection services, int count) where T : class
	{
		services.AddForwarding<T>(static _ => null!);

		if (count > 1)
		{
			Add<T[]>(services, count - 1);
		}
	}

	private static long LookUpAndMeasure(IServiceScopeFactory factory) => Measure(factory.CreateScope, static scope => LookUp<object>(scope.ServiceProvider, ServiceCount));

	/// <summary>
	///     The least that one of several equal scopes allocates: a garbage collection, which other tests force, drops caches
	///     of the runtime, and the scope that is measured then pays for them. The scopes are not
	///     disposed: the provider learns from a disposed one.
	/// </summary>
	private static long Measure(Func<IServiceScope> createScope, Action<IServiceScope> use)
	{
		var least = long.MaxValue;

		for (var i = 0; i < 5; i ++)
		{
			var before = GC.GetAllocatedBytesForCurrentThread();

			use(createScope());

			least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
		}

		return least;
	}

	/// <summary>Asks for services of different types; that none is registered is remembered as well.</summary>
	private static void LookUp<T>(IServiceProvider serviceProvider, int count) where T : class
	{
		Assert.IsNull(serviceProvider.GetImplementationEntry(TypeKey.ServiceKey<T, ValueTuple>()));

		if (count > 1)
		{
			LookUp<Tuple<T>>(serviceProvider, count - 1);
		}
	}
}
#endif
