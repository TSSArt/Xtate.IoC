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

public static class ServiceCollectionExtensions
{
	extension(SharedWithin sharedWithin)
	{
		internal InstanceScope GetScope() =>
			sharedWithin switch
			{
				SharedWithin.Container => InstanceScope.Singleton,
				SharedWithin.Scope     => InstanceScope.Scoped,
				_                      => throw Infra.Unmatched(sharedWithin)
			};
	}

	extension(IServiceCollection services)
	{
		internal void AddEntry(TypeKey serviceKey, InstanceScope instanceScope, Delegate factory) => services.Add(new ServiceEntry(serviceKey, instanceScope, factory));

		internal bool AddEntry(TypeKey serviceKey,
							   InstanceScope instanceScope,
							   Option option,
							   Delegate factory)
		{
			option.Validate(instanceScope is InstanceScope.Forwarding ? Option.IfNotRegistered : Option.IfNotRegistered | Option.DoNotDispose);

			if (option.Has(Option.IfNotRegistered) && services.IsRegistered(serviceKey))
			{
				return false;
			}

			if (option.Has(Option.DoNotDispose))
			{
				instanceScope = instanceScope switch
								{
									InstanceScope.Transient => InstanceScope.Forwarding,
									InstanceScope.Scoped    => InstanceScope.ScopedExternal,
									InstanceScope.Singleton => InstanceScope.SingletonExternal,
									_                       => instanceScope
								};
			}

			// Build the factory only after the registration has passed the option checks.
			services.AddEntry(serviceKey, instanceScope, factory is Func<Delegate> getFactory ? getFactory() : factory);

			return true;
		}

		public void AddModule<TModule>() where TModule : IModule, new()
		{
			if (!services.IsModuleRegistered<TModule>())
			{
				services.AddImplementationSync<TModule>().For<IModule>();

				new TModule { Services = services }.AddServices();
			}
		}

		public bool IsModuleRegistered<TModule>() where TModule : IModule, new() => services.IsRegistered(TypeKey.ImplementationKeyFast<TModule, Empty>());

		public FactoryImplementation<T> AddFactory<T>(Option option = Option.Default) where T : notnull => new(services, InstanceScope.Transient, synchronous: false, option);

		public FactoryImplementation<T> AddFactorySync<T>(Option option = Option.Default) where T : notnull => new(services, InstanceScope.Transient, synchronous: true, option);

		public FactoryImplementation<T> AddSharedFactory<T>(SharedWithin sharedWithin, Option option = Option.Default) where T : notnull =>
			new(services, sharedWithin.GetScope(), synchronous: false, option);

		public FactoryImplementation<T> AddSharedFactorySync<T>(SharedWithin sharedWithin, Option option = Option.Default) where T : notnull =>
			new(services, sharedWithin.GetScope(), synchronous: true, option);
	}
}