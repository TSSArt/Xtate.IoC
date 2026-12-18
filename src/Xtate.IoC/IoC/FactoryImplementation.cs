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

public readonly struct FactoryImplementation<TImplementation> where TImplementation : notnull
{
	private readonly IServiceCollection _serviceCollection;

	private readonly bool _synchronous;

	public FactoryImplementation(IServiceCollection serviceCollection,
								 InstanceScope instanceScope,
								 bool synchronous,
								 Option option = Option.Default)
	{
		_serviceCollection = serviceCollection;
		_synchronous = synchronous;

		Func<Delegate> getFactory = synchronous
			? ImplementationSyncFactoryProvider<TImplementation, Empty>.Delegate
			: ImplementationAsyncFactoryProvider<TImplementation, Empty>.Delegate;

		serviceCollection.AddEntry(TypeKey.ImplementationKey<TImplementation, Empty>(), instanceScope, option, getFactory);
	}

	public FactoryImplementation<TImplementation> For<TService>(Option option = Option.Default) => Register<TService, Empty>(sharedWithin: null, option);

	public FactoryImplementation<TImplementation> For<TService>(SharedWithin sharedWithin, Option option = Option.Default) => Register<TService, Empty>(sharedWithin, option);

	public FactoryImplementation<TImplementation> For<TService, TArg>(Option option = Option.Default) => Register<TService, TArg>(sharedWithin: null, option);

	public FactoryImplementation<TImplementation> For<TService, TArg>(SharedWithin sharedWithin, Option option = Option.Default) => Register<TService, TArg>(sharedWithin, option);

	public FactoryImplementation<TImplementation> For<TService, TArg1, TArg2>(Option option = Option.Default) => Register<TService, (TArg1, TArg2)>(sharedWithin: null, option);

	public FactoryImplementation<TImplementation> For<TService, TArg1, TArg2>(SharedWithin sharedWithin, Option option = Option.Default) => Register<TService, (TArg1, TArg2)>(sharedWithin, option);

	public FactoryImplementation<TImplementation> For<TService, TArg1, TArg2, TArg3>(Option option = Option.Default) => Register<TService, (TArg1, TArg2, TArg3)>(sharedWithin: null, option);

	public FactoryImplementation<TImplementation> For<TService, TArg1, TArg2, TArg3>(SharedWithin sharedWithin, Option option = Option.Default) =>
		Register<TService, (TArg1, TArg2, TArg3)>(sharedWithin, option);

	public FactoryImplementation<TImplementation> For<TService, TArg1, TArg2, TArg3, TArg4>(Option option = Option.Default) =>
		Register<TService, (TArg1, TArg2, TArg3, TArg4)>(sharedWithin: null, option);

	public FactoryImplementation<TImplementation> For<TService, TArg1, TArg2, TArg3, TArg4>(SharedWithin sharedWithin, Option option = Option.Default) =>
		Register<TService, (TArg1, TArg2, TArg3, TArg4)>(sharedWithin, option);

	private FactoryImplementation<TImplementation> Register<TService, TArg>(SharedWithin? sharedWithin, Option option)
	{
		Func<Delegate> getFactory = _synchronous
			? FactorySyncFactoryProvider<TImplementation, TService, TArg>.Delegate
			: FactoryAsyncFactoryProvider<TImplementation, TService, TArg>.Delegate;

		_serviceCollection.AddEntry(TypeKey.ServiceKey<TService, TArg>(), sharedWithin?.GetScope() ?? InstanceScope.Transient, option, getFactory);

		return this;
	}
}