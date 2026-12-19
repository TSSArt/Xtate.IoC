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

// Public fixtures are constructed through container reflection, including members unused by direct calls.
// ReSharper disable MemberCanBePrivate.Global, ClassNeverInstantiated.Global, UnusedMember.Global, UnusedAutoPropertyAccessor.Global

using System.Linq;

namespace Xtate.IoC.Test;

#pragma warning disable CA1822 // Mark members as static

[TestClass]
public class FactoryProviderTest
{
	private ServiceCollection _services = null!;

	[TestInitialize]
	public void Initialization()
	{
		_services = [];
	}

	[TestMethod]
	public async Task ConstructorDependencyFailure_PreservesTheCauseAndAllowsRetry()
	{
		var failure = new InvalidOperationException("constructor dependency");
		var dependency = new AsyncClass();
		var calls = 0;
		_services.AddTransient<AsyncClass>(_ => ++ calls == 1 ? throw failure : dependency);
		_services.AddType<SyncClass>();
		await using var provider = new Container(_services);

		var error = await Assert.ThrowsExactlyAsync<DependencyInjectionException>(async () => await provider.GetRequiredService<SyncClass>());
		Assert.AreSame(failure, error.InnerException);
		Assert.AreSame(dependency, (await provider.GetRequiredService<SyncClass>()).Unknown);
	}

	[TestMethod]
	public async Task RequiredMemberFailure_PreservesTheCauseAndAllowsRetry()
	{
		var failure = new InvalidOperationException("required member");
		var dependency = new DepSyncClass();
		var calls = 0;
		_services.AddTransient<DepSyncClass>(_ => ++ calls == 1 ? throw failure : dependency);
		_services.AddType<Sync2Class>();
		await using var provider = new Container(_services);

		var error = await Assert.ThrowsExactlyAsync<DependencyInjectionException>(async () => await provider.GetRequiredService<Sync2Class>());
		Assert.AreSame(failure, error.InnerException);
		Assert.AreSame(dependency, (await provider.GetRequiredService<Sync2Class>()).DepSyncClass);
	}

	[TestMethod]
	public void SynchronousRegistration_RejectsAnAsyncOnlyStaticFactory()
	{
		Assert.ThrowsExactly<DependencyInjectionException>(() => _services.AddTypeSync<AsyncStaticFactoryClass>());
		Assert.IsFalse(_services.IsRegistered<AsyncStaticFactoryClass>());
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task DefaultValueTypeDecorator_IsBoxedAsItsServiceInterface(bool synchronous)
	{
		_services.AddConstant<IComparable>(42);

		if (synchronous)
		{
			_services.AddDecoratorSync<int>().For<IComparable>();
		}
		else
		{
			_services.AddDecorator<int>().For<IComparable>();
		}

		await using var provider = new Container(_services);
		var result = synchronous ? provider.GetRequiredServiceSync<IComparable>() : await provider.GetRequiredService<IComparable>();
		Assert.AreEqual(expected: 0, result);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public void ClosedFactory_RejectsAConflictingGenericResult(bool synchronous)
	{
		var factory = ImplementationType.TypeOf<Factory<string>>();
		Assert.ThrowsExactly<DependencyInjectionException>(() => factory.GetMethodInfo<IService<int>, string>(synchronous));
		Assert.AreEqual(typeof(IService<string>), factory.GetMethodInfo<IService<string>, string>(synchronous).ReturnType);
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task GenericRegistrationGuardsFallbackInCollectionAndScope(bool inherited)
	{
		_services.AddTypeSync<Class<Any>>();

		if (!inherited)
		{
			AddFallback(_services);
		}

		await using var parent = new Container(_services);
		var scopes = parent.GetRequiredServiceSync<IServiceScopeFactory>();
		await using var scope = inherited ? scopes.CreateScope(AddFallback) : scopes.CreateScope();

		Assert.AreEqual(expected: 1, scope.ServiceProvider.GetServicesSync<Class<string>>().Count());

		static void AddFallback(IServiceCollection services)
		{
			Assert.IsTrue(services.IsRegistered<Class<Any>>());
			Assert.IsTrue(services.IsRegistered<Class<string>>());
			Assert.IsFalse(services.IsRegistered<Class<string>, int>());
			services.AddTypeSync<Class<string>>(Option.IfNotRegistered);
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task LookupThroughGenericAliasReadsOnlyTheMatchingImplementation(bool synchronous)
	{
		var registration = synchronous
			? _services.AddSharedImplementationSync<Implementation<Any>>(SharedWithin.Scope)
			: _services.AddSharedImplementation<Implementation<Any>>(SharedWithin.Scope);
		registration.For<IService<Any>>();
		await using var container = new Container(_services);

		var instance = await container.GetRequiredService<IService<int>>();
		Assert.AreSame(instance, container.GetServiceIfCreatedSync<IService<int>>());
		Assert.AreSame(instance, await container.GetServiceIfCreated<IService<int>>());
		Assert.IsNull(await container.GetServiceIfCreated<IService<long>>());
	}

	[TestMethod]
	public async Task ConcreteRegistrationDoesNotBlockGenericFallback()
	{
		_services.AddType<Class<string>>();
		Assert.IsFalse(_services.IsRegistered<Class<Any>>());

		await using var parent = new Container(_services);
		var scopes = parent.GetRequiredServiceSync<IServiceScopeFactory>();
		await using var scope = scopes.CreateScope(services =>
												   {
													   Assert.IsFalse(services.IsRegistered<Class<Any>>());
													   services.AddType<Class<Any>>(Option.IfNotRegistered);
												   });

		Assert.IsNotNull(await scope.ServiceProvider.GetRequiredService<Class<int>>());
	}

	[TestMethod]
	[DataRow(SharedWithin.Scope)]
	[DataRow(SharedWithin.Container)]
	public async Task GenericFallbackSearchesPastANonMatchingParentRegistration(SharedWithin lifetime)
	{
		const Option options = Option.IfNotRegistered | Option.DoNotDispose;
		_services.AddSharedTypeSync<Class<Integer>>(lifetime, options);
		await using var root = new Container(_services);
		var original = root.GetRequiredServiceSync<Class<int>>();
		await using var child = root.GetRequiredServiceSync<IServiceScopeFactory>()
									.CreateScope(services =>
													 services.AddSharedTypeSync<Class<string>>(lifetime, options));
		await using var grandchild = child.ServiceProvider.GetRequiredServiceSync<IServiceScopeFactory>()
										  .CreateScope(services =>
													   {
														   Assert.IsTrue(services.IsRegistered<Class<int>>());
														   Assert.IsTrue(services.IsRegistered<Class<string>>());
														   Assert.IsFalse(services.IsRegistered<Class<DateTime>>());
														   services.AddTypeSync<Class<int>>(Option.IfNotRegistered);
													   });

		var provider = grandchild.ServiceProvider;
		Assert.AreSame(lifetime == SharedWithin.Container ? original : null, await provider.GetServiceIfCreated<Class<int>>());
		var resolved = provider.GetServicesSync<Class<int>>().Single();
		Assert.AreSame(resolved, provider.GetServiceIfCreatedSync<Class<int>>());
		Assert.IsNull(await provider.GetServiceIfCreated<Class<long>>());
	}

	[TestMethod]
	public void GenericRegistrationMatchesStubAndArgumentSignature()
	{
		_services.AddType<Class<Integer>, string, Any>();

		Assert.IsTrue(_services.IsRegistered<Class<int>, string, long>());
		Assert.IsFalse(_services.IsRegistered<Class<string>, string, long>());
		Assert.IsFalse(_services.IsRegistered<Class<int>, long, string>());
		Assert.IsFalse(_services.IsRegistered<Class<int>, string>());
		Assert.IsFalse(_services.IsRegistered<Class<Any>, string, Any>());
	}

	[TestMethod]
	public void GenericAliasesAndFactoryProductsMatchWithoutCreatingServices()
	{
		_services.AddImplementation<Implementation<Any>>().For<IService<Any>>();
		_services.AddFactorySync<Factory<Any>>().For<IService<Any>, string>();

		CheckRegistrations(services =>
						   {
							   Assert.IsTrue(services.IsRegistered<IService<Any>>());
							   Assert.IsTrue(services.IsRegistered<IService<long>>());
							   Assert.IsTrue(services.IsRegistered<IService<long>, string>());
							   Assert.IsFalse(services.IsRegistered<IService<long>, int>());
							   Assert.IsFalse(services.IsRegistered<Implementation<long>>());
							   Assert.IsTrue(services.IsRegistered(TypeKey.ImplementationKey<Implementation<long>, ValueTuple>()));
						   });
	}

	[TestMethod]
	public void GenericDelegateRegistrationRequiresACompatibleDelegate()
	{
		_services.AddTransient<Class<Any>>(_ => new Class<Any>());
		_services.AddTransient<Class<string>, object>((_, _) => new Class<string>());

		CheckRegistrations(services =>
						   {
							   Assert.IsTrue(services.IsRegistered<Class<Any>>());
							   Assert.IsFalse(services.IsRegistered<Class<int>>());
							   Assert.IsTrue(services.IsRegistered<Class<string>, string>());
							   Assert.IsFalse(services.IsRegistered<Class<string>, Any>());
						   });
	}

	private void CheckRegistrations(Action<IServiceCollection> check)
	{
		check(_services);
		using var parent = new Container(_services);
		using var scope = parent.GetRequiredServiceSync<IServiceScopeFactory>().CreateScope(check);
	}

	[TestMethod]
	public async Task AsyncNotResolvedTypeTest()
	{
		// Arrange
		_services.AddType<Class<Integer>>();
		var sp = _services.BuildProvider();

		// Act
		var obj = await sp.GetService<Class<string>>();

		// Assert
		Assert.IsNull(obj);
	}

	[TestMethod]
	public async Task AsyncResolvedTypeTest()
	{
		// Arrange
		_services.AddType<Class<Integer>>();
		var sp = _services.BuildProvider();

		// Act
		var obj = await sp.GetRequiredService<Class<int>>();

		// Assert
		Assert.AreEqual(expected: "Int32", obj.ToString());
	}

	[TestMethod]
	public void SyncNotResolvedTypeTest()
	{
		// Arrange
		_services.AddTypeSync<Class<Integer>>();
		var sp = _services.BuildProvider();

		// Act
		var obj = sp.GetSyncFactory<Class<string>>()();

		// Assert
		Assert.IsNull(obj);
	}

	[TestMethod]
	public void SyncResolvedTypeTest()
	{
		// Arrange
		_services.AddTypeSync<Class<Integer>>();
		var sp = _services.BuildProvider();

		// Act
		var obj = sp.GetRequiredSyncFactory<Class<int>>()();

		// Assert
		Assert.AreEqual(expected: "Int32", obj.ToString());
	}

	[TestMethod]
	public void IncorrectTypeTest()
	{
		// Arrange
		var fct = _services.AddImplementation<Class<Any>>();

		// Act

		// Assert
		Assert.ThrowsExactly<DependencyInjectionException>([ExcludeFromCodeCoverage]() => fct.For<IEnumerable>());
	}

	[TestMethod]
	public void IncorrectImplementationTest()
	{
		// Arrange
		var fct = _services.AddImplementation<Implementation<Any>>();

		// Act

		// Assert
		Assert.ThrowsExactly<DependencyInjectionException>([ExcludeFromCodeCoverage]() => fct.For<IEnumerable>());
	}

	[TestMethod]
	public void IncorrectImplementationSyncTest()
	{
		// Arrange
		var fct = _services.AddImplementationSync<Implementation<Any>>();

		// Act

		// Assert
		Assert.ThrowsExactly<DependencyInjectionException>([ExcludeFromCodeCoverage]() => fct.For<IEnumerable>());
	}

	[TestMethod]
	public async Task NotResolvedServiceTest()
	{
		// Arrange
		_services.AddImplementation<Implementation<Integer>>().For<IService<Integer>>();
		var sp = _services.BuildProvider();

		// Act
		var obj = await sp.GetService<IService<string>>();

		// Assert
		Assert.IsNull(obj);
	}

	[TestMethod]
	public async Task NotResolvedServiceArgTest()
	{
		// Arrange
		_services.AddImplementation<Implementation<Integer>, string>().For<IService<Integer>>();
		var sp = _services.BuildProvider();

		// Act
		var obj = await sp.GetService<IService<Integer>, int>(3);

		// Assert
		Assert.IsNull(obj);
	}

	[TestMethod]
	public void NotResolvedServiceSyncTest()
	{
		// Arrange
		_services.AddImplementationSync<Implementation<Integer>>().For<IService<Integer>>();
		var sp = _services.BuildProvider();

		// Act
		var obj = sp.GetServiceSync<IService<string>>();

		// Assert
		Assert.IsNull(obj);
	}

	[TestMethod]
	public void NotResolvedServiceSyncArgTest()
	{
		// Arrange
		_services.AddImplementationSync<Implementation<Integer>, string>().For<IService<Integer>>();
		var sp = _services.BuildProvider();

		// Act
		var obj = sp.GetServiceSync<IService<Integer>, int>(4);

		// Assert
		Assert.IsNull(obj);
	}

	[TestMethod]
	public async Task StubNonGenTypeTest()
	{
		// Arrange
		_services.AddImplementation<ImplementationLong>().For<IService<long>>();
		var sp = _services.BuildProvider();

		// Act
		var obj = await sp.GetService<IService<long>>();

		// Assert
		Assert.IsNotNull(obj);
	}

	[TestMethod]
	public void StubTypeTest()
	{
		// Arrange
		_services.AddImplementation<Implementation<Integer>>().For<IService<Integer>>();
		var sp = _services.BuildProvider();

		// Act

		// Assert
		Assert.ThrowsExactly<DependencyInjectionException>([ExcludeFromCodeCoverage]() => sp.GetService<IService<Integer>>().AsTask());
	}

	[TestMethod]
	public void StubTypeSyncTest()
	{
		// Arrange
		_services.AddImplementationSync<Implementation<Integer>>().For<IService<Integer>>();
		var sp = _services.BuildProvider();

		// Act

		// Assert
		Assert.ThrowsExactly<DependencyInjectionException>([ExcludeFromCodeCoverage]() => sp.GetServiceSync<IService<Integer>>());
	}

	[TestMethod]
	public void IncorrectServiceTest()
	{
		// Arrange
		var fct = _services.AddImplementation<Implementation<Integer>>();

		// Act

		// Assert
		Assert.ThrowsExactly<DependencyInjectionException>([ExcludeFromCodeCoverage]() => fct.For<IService<string>>());
	}

	[TestMethod]
	public void IncorrectDecoratorTest()
	{
		// Arrange
		_services.AddImplementation<Decorated<Any>>().For<IService<Any>>();
		var fct = _services.AddDecorator<Decorator<Any>>();

		// Act

		// Assert
		Assert.ThrowsExactly<DependencyInjectionException>([ExcludeFromCodeCoverage]() => fct.For<IService<string>>());
	}

	[TestMethod]
	public void IncorrectDecoratorSyncTest()
	{
		// Arrange
		_services.AddImplementationSync<Decorated<Any>>().For<IService<Any>>();
		var fct = _services.AddDecoratorSync<Decorator<Any>>();

		// Act

		// Assert
		Assert.ThrowsExactly<DependencyInjectionException>([ExcludeFromCodeCoverage]() => fct.For<IService<string>>());
	}

	[TestMethod]
	public async Task IncorrectFactoryTest()
	{
		// Arrange
		_services.AddFactory<Factory>().For<IService<long>, string>();
		var sp = _services.BuildProvider();

		// Act

		// Assert
		await Assert.ThrowsExactlyAsync<MissedServiceException>([ExcludeFromCodeCoverage] async () => await sp.GetRequiredService<IService<long>, string>("D"));
	}

	[TestMethod]
	public void IncorrectFactorySyncTest()
	{
		// Arrange
		_services.AddFactorySync<Factory>().For<IService<long>, string>();
		var sp = _services.BuildProvider();

		// Act

		// Assert
		Assert.ThrowsExactly<MissedServiceException>([ExcludeFromCodeCoverage]() => sp.GetRequiredServiceSync<IService<long>, string>("D"));
	}

	[TestMethod]
	public async Task IncorrectFactoryGenericTest()
	{
		// Arrange
		_services.AddFactory<Factory<Integer>>().For<IService<Integer>, string>();
		var sp = _services.BuildProvider();

		// Act
		var service = await sp.GetService<IService<string>, string>("D");

		// Assert
		Assert.IsNull(service);
	}

	[TestMethod]
	public async Task IncorrectFactoryGenericArgTest()
	{
		// Arrange
		_services.AddFactory<Factory<Integer>>().For<IService<Integer>, string>();
		var sp = _services.BuildProvider();

		// Act
		var service = await sp.GetService<IService<Integer>, int>(55);

		// Assert
		Assert.IsNull(service);
	}

	[TestMethod]
	public void IncorrectFactoryGenericSyncTest()
	{
		// Arrange
		_services.AddFactorySync<Factory<Integer>>().For<IService<Integer>, string>();
		var sp = _services.BuildProvider();

		// Act
		var service = sp.GetServiceSync<IService<string>, string>("D");

		// Assert
		Assert.IsNull(service);
	}

	[TestMethod]
	public void IncorrectFactoryGenericSyncArgTest()
	{
		// Arrange
		_services.AddFactorySync<Factory<Integer>>().For<IService<Integer>, string>();
		var sp = _services.BuildProvider();

		// Act
		var service = sp.GetServiceSync<IService<Integer>, int>(33);

		// Assert
		Assert.IsNull(service);
	}

	[TestMethod]
	public async Task FactoryGeneric2Test()
	{
		// Arrange
		_services.AddFactory<Factory<Integer, int>>().For<IService<Integer>>();
		var sp = _services.BuildProvider();

		// Act
		var service = await sp.GetRequiredService<IService<long>>();

		// Assert
		Assert.IsNotNull(service);
	}

	[TestMethod]
	public async Task ClassFactoryFuncArgTest()
	{
		// Arrange
		_services.AddType<Class, int>();
		_services.AddType<ContainerFuncArg>();
		var sp = _services.BuildProvider();

		// Act
		var service = await sp.GetRequiredService<ContainerFuncArg>();

		// Assert
		Assert.IsNotNull(service);
	}

	[TestMethod]
	public async Task ClassFactoryTest()
	{
		// Arrange
		_services.AddType<Class, int>();
		_services.AddType<ContainerFuncArg>();
		var sp = _services.BuildProvider();

		// Act
		var service = await sp.GetRequiredService<ContainerFuncArg>();

		// Assert
		Assert.IsNotNull(service);
	}

	[TestMethod]
	public async Task ClassMultiFactoryTest()
	{
		// Arrange
		_services.AddType<Class>();
		_services.AddType<Class, int>();
		_services.AddType<ContainerMultiFactoryArg>();
		var sp = _services.BuildProvider();

		// Act
		var service = await sp.GetRequiredService<ContainerMultiFactoryArg>();

		// Assert
		Assert.IsNotNull(service);
	}

	[TestMethod]
	public void TwoConstructorTest()
	{
		// Arrange

		// Act

		// Assert
		Assert.ThrowsExactly<DependencyInjectionException>([ExcludeFromCodeCoverage]() => _services.AddType<TwoConstructor>());
	}

	[TestMethod]
	public async Task ObsoleteConstructorTest()
	{
		// Arrange
		_services.AddType<Class<int>>();
		_services.AddType<ObsoleteConstructor>();
		var sp = _services.BuildProvider();

		// Act
		var service = await sp.GetRequiredService<ObsoleteConstructor>();

		// Assert
		Assert.IsNotNull(service);
	}

	[TestMethod]
	public void NoConstructorTest()
	{
		// Arrange

		// Act

		// Assert
		Assert.ThrowsExactly<DependencyInjectionException>([ExcludeFromCodeCoverage]() => _services.AddType<NoConstructor>());
	}

	[TestMethod]
	public async Task MultipleObsoleteConstructorTest()
	{
		// Arrange
		_services.AddType<Class<int>>();
		_services.AddType<MultipleObsoleteConstructor>();
		var sp = _services.BuildProvider();

		// Act
		var service = await sp.GetRequiredService<MultipleObsoleteConstructor>();

		// Assert
		Assert.IsNotNull(service);
	}

	[TestMethod]
	public void IncorrectSyncAsyncTest()
	{
		// Arrange
		_services.AddType<AsyncClass>();
		_services.AddTypeSync<SyncClass>();
		var sp = _services.BuildProvider();

		// Act

		// Assert
		Assert.ThrowsExactly<DependencyInjectionException>([ExcludeFromCodeCoverage]() => sp.GetRequiredSyncFactory<SyncClass>()());
	}

	[TestMethod]
	public async Task ClassWithErrorTest()
	{
		// Arrange
		_services.AddType<ErrorClass>();
		var sp = _services.BuildProvider();

		// Act

		// Assert
		await Assert.ThrowsExactlyAsync<DependencyInjectionException>([ExcludeFromCodeCoverage] async () => await sp.GetRequiredService<ErrorClass>());
	}

	[TestMethod]
	public async Task AsyncStaticFactoryAddTypeTest()
	{
		// Arrange
		_services.AddType<AsyncStaticFactoryClass>();
		var sp = _services.BuildProvider();

		// Act
		var obj = await sp.GetRequiredService<AsyncStaticFactoryClass>();

		// Assert
		Assert.AreEqual(nameof(AsyncStaticFactoryClass), obj.ToString());
	}

	[TestMethod]
	public async Task DecorAsyncStaticFactoryAddTypeTest()
	{
		// Arrange
		_services.AddImplementation<AsyncStaticFactoryClass>().For<IDecor>();
		_services.AddDecorator<DecoratorAsyncStaticFactoryClass>().For<IDecor>();
		var sp = _services.BuildProvider();

		// Act
		var obj = await sp.GetRequiredService<IDecor>();

		// Assert
		Assert.AreEqual(nameof(DecoratorAsyncStaticFactoryClass), obj.ToString());
	}

	public class Integer : IStub
	{
	#region Interface IStub

		public bool IsMatch(Type type)
		{
			return Type.GetTypeCode(type) switch
				   {
					   TypeCode.Int16 or
						   TypeCode.UInt16 or
						   TypeCode.Int32 or
						   TypeCode.UInt32 or
						   TypeCode.Int64 or
						   TypeCode.UInt64 => true,
					   _ => false
				   };
		}

	#endregion
	}

	// Generic parameters distinguish service keys and reflection-matching test cases.
	// ReSharper disable once UnusedTypeParameter
	public interface IService<T>;

	[ExcludeFromCodeCoverage]
	public class ImplementationLong : IService<long>
	{
		public override string ToString() => nameof(Int64);
	}

	[ExcludeFromCodeCoverage]
	public class Implementation<T> : IService<T>
	{
		public override string ToString() => typeof(T).Name;
	}

	[ExcludeFromCodeCoverage]
	public class Class<T>
	{
		public override string ToString() => typeof(T).Name;
	}

	[ExcludeFromCodeCoverage]
	public class Class;

	[ExcludeFromCodeCoverage]
	public class ContainerFuncArg(Func<int, Class> _)
	{
		public Func<int, Class> Unknown { get; } = _;
	}

	[ExcludeFromCodeCoverage]
	public class ContainerMultiFactoryArg(Func<Class?> _, Func<int, Class> __, Func<int, Class?> ___)
	{
		public Func<Class?> Unknown1 { get; } = _;

		public Func<int, Class> Unknown2 { get; } = __;

		public Func<int, Class?> Unknown3 { get; } = ___;
	}

	[ExcludeFromCodeCoverage]
	public class Factory
	{
		public IService<long> GetService(string _) => null!;
	}

	[ExcludeFromCodeCoverage]
	public class Factory<T>
	{
		public IService<T> GetService(string _) => null!;
	}

	[ExcludeFromCodeCoverage]

	// Generic parameters distinguish service keys and reflection-matching test cases.
	// ReSharper disable once UnusedTypeParameter
	public class Factory<T1, T2>
	{
		public IService<T1> GetService() => new Decorated<T1>();
	}

	[ExcludeFromCodeCoverage]
	public class Decorated<T> : IService<T>
	{
		public override string ToString() => typeof(T).Name;
	}

	[ExcludeFromCodeCoverage]
	public class Decorator<T>(IService<T> decorated) : IService<T>
	{
		public IService<T> Decorated { get; } = decorated;

		public override string ToString() => $"{typeof(T).Name}:{Decorated}";
	}

	[ExcludeFromCodeCoverage]
	public class TwoConstructor
	{
		public TwoConstructor([UsedImplicitly] int _) { }

		public TwoConstructor([UsedImplicitly] string _) { }
	}

	[ExcludeFromCodeCoverage]
	public class ObsoleteConstructor
	{
		public ObsoleteConstructor([UsedImplicitly] Class<int> _) { }

		[Obsolete("For test")]
		public ObsoleteConstructor([UsedImplicitly] Class<string> _) { }
	}

	[ExcludeFromCodeCoverage]
	public class MultipleObsoleteConstructor
	{
		public MultipleObsoleteConstructor([UsedImplicitly] Class<int> _) { }

		[Obsolete("For test")]
		public MultipleObsoleteConstructor([UsedImplicitly] Class<string> _) { }

		[Obsolete("For test")]
		public MultipleObsoleteConstructor([UsedImplicitly] Class<long> _) { }
	}

	[ExcludeFromCodeCoverage]

	// Intentionally has no public constructor to test rejection.
	// ReSharper disable once ClassWithOnlyPrivateConstructors
	[UsedImplicitly]
	public class NoConstructor
	{
		private NoConstructor() { }
	}

	[ExcludeFromCodeCoverage]
	public class AsyncClass;

	[ExcludeFromCodeCoverage]
	public class SyncClass(AsyncClass _)
	{
		public AsyncClass Unknown { get; } = _;
	}

	[ExcludeFromCodeCoverage]
	public class ErrorClass
	{
		public ErrorClass() => throw new ApplicationException("Hmm");
	}

	public interface IDecor;

	[ExcludeFromCodeCoverage]
	public class AsyncStaticFactoryClass : IDecor
	{
		private AsyncStaticFactoryClass() { }

		public static async ValueTask<AsyncStaticFactoryClass> CreateAsync()
		{
			await Task.Yield();

			return new AsyncStaticFactoryClass();
		}

		public override string ToString() => nameof(AsyncStaticFactoryClass);
	}

	[ExcludeFromCodeCoverage]
	public class DecoratorAsyncStaticFactoryClass : IDecor
	{
		private DecoratorAsyncStaticFactoryClass() { }

		public static async ValueTask<DecoratorAsyncStaticFactoryClass> CreateAsync([UsedImplicitly] IDecor innerDecor)
		{
			await Task.Yield();

			return new DecoratorAsyncStaticFactoryClass();
		}

		public override string ToString() => nameof(DecoratorAsyncStaticFactoryClass);
	}
}