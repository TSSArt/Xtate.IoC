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

namespace Xtate.IoC;

public class ServiceProvider : IServiceProvider, IServiceScopeFactory, ITypeKeyAction, IDisposable, IAsyncDisposable
{
	private const int MinScopeCapacity = 31;

	private readonly Cache<TypeKey, ImplementationEntry?> _services;

	private readonly SharedObjectsBin _sharedObjectsBin;

	private readonly ServiceProvider? _sourceServiceProvider;

	private CancellationTokenSource? _disposeTokenSource;

	/// <summary>
	///     The most services a disposed scope of this provider knew. The scopes of one provider are alike, and a scope that
	///     starts with the capacity it needs does not copy its services each time it outgrows the previous one. It is only
	///     an estimate: threads that read or write it at the same time need no order.
	/// </summary>
	private int _maxScopeServicesCount;

	public ServiceProvider(IServiceCollection services)
	{
		_sourceServiceProvider = null;
		_sharedObjectsBin = new SharedObjectsBin();
		_disposeTokenSource = new CancellationTokenSource();
		DisposeToken = _disposeTokenSource.Token;

		try
		{
			_services = new Cache<TypeKey, ImplementationEntry?>(GroupServices(services));
			Initialization(services);
		}
		catch
		{
			using var disposeTokenSource = _disposeTokenSource;
			using var sharedObjectsBin = _sharedObjectsBin;
			using var objectsBin = ObjectsBin;

			_disposeTokenSource = null;
			disposeTokenSource.Cancel();

			throw;
		}
	}

	protected ServiceProvider(ServiceProvider sourceServiceProvider, IServiceCollection? additionalServices = null)
	{
		_sourceServiceProvider = sourceServiceProvider;
		_sharedObjectsBin = sourceServiceProvider._sharedObjectsBin;
		_disposeTokenSource = new CancellationTokenSource();
		DisposeToken = _disposeTokenSource.Token;

		try
		{
			var capacity = Math.Max(additionalServices?.Count ?? 0, sourceServiceProvider._maxScopeServicesCount);
			_services = new Cache<TypeKey, ImplementationEntry?>(Math.Max(MinScopeCapacity, capacity));

			foreach (var pair in GroupServices(additionalServices))
			{
				_services.TryAdd(pair.Key, pair.Value);
			}

			Initialization(additionalServices is null ? [] : additionalServices);
			_sharedObjectsBin.AddReference();
		}
		catch
		{
			using var disposeTokenSource = _disposeTokenSource;
			using var objectsBin = ObjectsBin;

			_disposeTokenSource = null;
			disposeTokenSource.Cancel();

			throw;
		}
	}

	public ObjectsBin ObjectsBin { get; } = new();

	public ObjectsBin SharedObjectsBin => _sharedObjectsBin;

#region Interface IAsyncDisposable

	public async ValueTask DisposeAsync()
	{
		await DisposeAsyncCore().ConfigureAwait(false);

		Dispose(false);

		GC.SuppressFinalize(this);
	}

#endregion

#region Interface IDisposable

	public void Dispose()
	{
		Dispose(true);

		GC.SuppressFinalize(this);
	}

#endregion

#region Interface IServiceProvider

	public ImplementationEntry? GetImplementationEntry(TypeKey typeKey)
	{
		if (_services.TryGetValue(typeKey, out var entry))
		{
			return entry;
		}

		if (typeKey is SimpleTypeKey simpleKey)
		{
			return _services.GetOrAdd(typeKey, CopyEntries(simpleKey));
		}

		typeKey.DoTypedAction(this);

		_services.TryGetValue(typeKey, out entry);

		return entry;
	}

	public IInitializationHandler? InitializationHandler { get; private set; }

	public IServiceProviderActions[]? Actions { get; private set; }

	public CancellationToken DisposeToken { get; }

#endregion

#region Interface IServiceScopeFactory

	IServiceScope IServiceScopeFactory.CreateScope() => new ServiceProviderScope(this);

	IServiceScope IServiceScopeFactory.CreateScope(Action<IServiceCollection> configureServices)
	{
		var additionalServices = new SourceServiceCollection(this);
		configureServices(additionalServices);

		return new ServiceProviderScope(this, additionalServices);
	}

#endregion

#region Interface ITypeKeyAction

	void ITypeKeyAction.TypedAction<T, TArg>(TypeKey typeKey) => _services.TryAdd(typeKey, CreateEntries<T, TArg>((GenericTypeKey)typeKey));

#endregion

	private void Initialization(IReadOnlyCollection<ServiceEntry> services)
	{
		InitializationHandler = GetInitializationHandlerService();

		if (GetActionsService() is { } actions)
		{
			Actions = actions;

			foreach (var action in actions)
			{
				if (action.RegisterServices(services.Count) is { } serviceProviderDataActions)
				{
					foreach (var service in services)
					{
						serviceProviderDataActions.RegisterService(service);
					}
				}
			}
		}
	}

	private IEnumerable<KeyValuePair<TypeKey, ImplementationEntry?>> GroupServices(IServiceCollection? services)
	{
		var servicesCount = services?.Count ?? 0;

		if (_sourceServiceProvider is not null && servicesCount == 0)
		{
			return [];
		}

		const int internalServicesCount = 3; /*IInitializationHandler, IServiceProvider, IServiceScopeFactory*/
		var groupedServices = new Dictionary<TypeKey, ImplementationEntry?>(servicesCount + internalServicesCount);

		if (_sourceServiceProvider is null)
		{
			AddRegistration(groupedServices, new ServiceEntry(TypeKey.ServiceKeyFast<IInitializationHandler, Empty>(), InstanceScope.Forwarding, GetInitializationHandler));

			static IInitializationHandler GetInitializationHandler(IServiceProvider serviceProvider, Empty _) => AsyncInitializationHandler.Instance;
		}

		if (services is not null)
		{
			foreach (var registration in services)
			{
				AddRegistration(groupedServices, registration);
			}
		}

		var serviceProviderKey = TypeKey.ServiceKeyFast<IServiceProvider, Empty>();

		if (_sourceServiceProvider is null || groupedServices.ContainsKey(serviceProviderKey))
		{
			AddRegistration(groupedServices, new ServiceEntry(serviceProviderKey, InstanceScope.Forwarding, GetServiceProvider));

			static IServiceProvider GetServiceProvider(IServiceProvider serviceProvider, Empty _) => serviceProvider;
		}

		var serviceScopeFactoryKey = TypeKey.ServiceKeyFast<IServiceScopeFactory, Empty>();

		if (_sourceServiceProvider is null || groupedServices.ContainsKey(serviceScopeFactoryKey))
		{
			AddRegistration(groupedServices, new ServiceEntry(serviceScopeFactoryKey, InstanceScope.Forwarding, GetServiceScopeFactory));

			static IServiceScopeFactory GetServiceScopeFactory(IServiceProvider serviceProvider, Empty _) => (IServiceScopeFactory)serviceProvider;
		}

		return groupedServices.AsEnumerable();
	}

	private void AddRegistration(Dictionary<TypeKey, ImplementationEntry?> services, in ServiceEntry service)
	{
		var simpleTypeKey = service.Key as SimpleTypeKey;
		var typeKey = simpleTypeKey ?? ((GenericTypeKey)service.Key).DefinitionKey;

		if (!services.TryGetValue(typeKey, out var lastEntry) && simpleTypeKey is not null)
		{
			lastEntry = CopyEntries(simpleTypeKey);
		}

		CreateImplementationEntry(service).AddToChain(ref lastEntry);
		services[typeKey] = lastEntry;
	}

	private ImplementationEntry? GetImplementationEntry(SimpleTypeKey typeKey)
	{
		if (!_services.TryGetValue(typeKey, out var entry))
		{
			entry = _services.GetOrAdd(typeKey, CopyEntries(typeKey));
		}

		return entry;
	}

	private IInitializationHandler? GetInitializationHandlerService()
	{
		var entry = GetImplementationEntry((SimpleTypeKey)TypeKey.ServiceKeyFast<IInitializationHandler, Empty>());

		Infra.NotNull(entry);

		return entry.GetServiceSync<IInitializationHandler, Empty>(default);
	}

	private IServiceProviderActions[]? GetActionsService()
	{
		var entry = GetImplementationEntry((SimpleTypeKey)TypeKey.ServiceKeyFast<IServiceProviderActions, Empty>());

		return entry?.GetServicesSync<IServiceProviderActions, Empty>(default).ToArray();
	}

	private ImplementationEntry? CopyEntries(TypeKey typeKey)
	{
		ImplementationEntry? lastEntry = null;

		if (_sourceServiceProvider?.GetImplementationEntry(typeKey) is { } sourceEntry)
		{
			foreach (var entry in sourceEntry.AsChain())
			{
				entry.CreateNew(this).AddToChain(ref lastEntry);
			}
		}

		return lastEntry;
	}

	private ImplementationEntry? CreateEntries<T, TArg>(GenericTypeKey typeKey)
	{
		var lastEntry = CopyEntries(typeKey);

		if (_services.TryGetValue(typeKey.DefinitionKey, out var genericEntry) && genericEntry is not null)
		{
			foreach (var entry in genericEntry.AsChain())
			{
				var factory = entry.Factory switch
							  {
								  Func<DelegateFactory> resolver                                => resolver().GetDelegate<T, TArg>(),
								  var direct when DelegateFactory.IsCompatible<T, TArg>(direct) => direct,
								  _                                                             => null
							  };

				if (factory is not null)
				{
					entry.CreateNew(this, factory).AddToChain(ref lastEntry);
				}
			}
		}

		return lastEntry;
	}

	protected virtual ImplementationEntry CreateImplementationEntry(ServiceEntry service) =>
		service.InstanceScope switch
		{
			InstanceScope.Transient         => new TransientImplementationEntry(this, service.Factory),
			InstanceScope.Forwarding        => new ForwardingImplementationEntry(this, service.Factory),
			InstanceScope.Scoped            => new ScopedOwnerImplementationEntry(this, service.Factory),
			InstanceScope.ScopedExternal    => new ScopedImplementationEntry(this, service.Factory),
			InstanceScope.Singleton         => new SingletonOwnerImplementationEntry(this, service.Factory),
			InstanceScope.SingletonExternal => new SingletonImplementationEntry(this, service.Factory),
			_                               => throw Infra.Unmatched(service.InstanceScope)
		};

	~ServiceProvider() => Dispose(false);

	protected virtual void Dispose(bool disposing)
	{
		if (Interlocked.Exchange(ref _disposeTokenSource, value: null) is not { } disposeTokenSource)
		{
			return;
		}

		var isLastReference = _sharedObjectsBin.RemoveReference();

		if (!disposing)
		{
			return;
		}

		TellServicesCount();

		using var source = disposeTokenSource;
		using var sharedObjectsBin = isLastReference ? _sharedObjectsBin : null;
		using var objectsBin = ObjectsBin;

		source.Cancel();
	}

	protected virtual async ValueTask DisposeAsyncCore()
	{
		if (Interlocked.Exchange(ref _disposeTokenSource, value: null) is not { } disposeTokenSource)
		{
			return;
		}

		TellServicesCount();

		using var source = disposeTokenSource;

		try
		{
			await using var objectsBin = ObjectsBin.ConfigureAwait(false);

			await source.CancelAsync().ConfigureAwait(false);
		}
		finally
		{
			if (_sharedObjectsBin.RemoveReference())
			{
				await _sharedObjectsBin.DisposeAsync().ConfigureAwait(false);
			}
		}
	}

	private void TellServicesCount()
	{
		if (_sourceServiceProvider is { } sourceServiceProvider)
		{
			sourceServiceProvider._maxScopeServicesCount = Math.Max(sourceServiceProvider._maxScopeServicesCount, _services.Count);
		}
	}

	internal class SourceServiceCollection(ServiceProvider serviceProvider) : ServiceCollection, IServiceCollection
	{
	#region Interface IServiceCollection

		bool IServiceCollection.IsRegistered(TypeKey key)
		{
			if (IsRegistered(key))
			{
				return true;
			}

			var generic = key as GenericTypeKey;
			var lookupKey = generic?.DefinitionKey ?? key;

			for (var sp = serviceProvider; sp is not null; sp = sp._sourceServiceProvider)
			{
				if (!sp._services.TryGetValue(lookupKey, out var entries) || entries is null)
				{
					continue;
				}

				foreach (var entry in entries.AsChain())
				{
					if (generic is null || generic.Matches(entry.Factory))
					{
						return true;
					}
				}
			}

			return false;
		}

	#endregion
	}
}