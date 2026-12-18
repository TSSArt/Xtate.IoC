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

internal abstract class DelegateFactory
{
	public abstract Delegate? GetDelegate<T, TArg>();

	protected abstract bool MatchesRequest<T, TArg>();

	public static bool Matches<T, TArg>(Delegate factory)
	{
		// A request containing placeholders asks for that exact pattern, not one of its specializations.
		if (factory is Func<DelegateFactory> resolver)
		{
			var registration = resolver();

			return registration is DelegateFactory<T, TArg> ||
				   (DelegateFactory<T, TArg>.IsResolved && registration.MatchesRequest<T, TArg>());
		}

		// Delegate variance can otherwise turn an object argument into a match for Any.
		return IsCompatible<T, TArg>(factory, !DelegateFactory<T, TArg>.IsResolved);
	}

	public static bool IsCompatible<T, TArg>(Delegate factory, bool exact = false)
	{
		var exactType = exact ? factory.GetType() : null;

		return MatchesSignature<Func<IServiceProvider, TArg, ValueTask<T?>>>(factory, exactType) ||
			   MatchesSignature<Func<IServiceProvider, TArg, T?>>(factory, exactType) ||
			   MatchesSignature<Func<IServiceProvider, T, TArg, ValueTask<T?>>>(factory, exactType) ||
			   MatchesSignature<Func<IServiceProvider, T, TArg, T?>>(factory, exactType);

		static bool MatchesSignature<TDelegate>(Delegate factory, Type? exactType) where TDelegate : Delegate => exactType is null ? factory is TDelegate : exactType == typeof(TDelegate);
	}
}

internal abstract class DelegateFactory<TService, TArg> : DelegateFactory
{
	public static bool IsResolved { get; } = StubType.IsResolvedType(typeof(TService)) && StubType.IsResolvedType(typeof(TArg));

	protected sealed override bool MatchesRequest<TResolved, TResolvedArg>() => IsMatch<TResolved, TResolvedArg>();

	public static bool IsMatch<TResolved, TResolvedArg>() => StubType.IsMatch(typeof(TService), typeof(TResolved)) && StubType.IsMatch(typeof(TArg), typeof(TResolvedArg));
}