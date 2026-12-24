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

namespace Xtate.IoC.Test;

[TestClass]
public class FuncConverterTest
{
	[TestMethod]
	public void Cast_EventHandler_ThrowsInvalidCastException()
	{
		// Arrange & Act & Assert
		Assert.ThrowsExactly<InvalidCastException>([ExcludeFromCodeCoverage]() => { FuncConverter.Cast<ValueTuple, bool, EventHandler>(MyFunc); });

		return;

		[ExcludeFromCodeCoverage]
		static bool MyFunc(ValueTuple _) => false;
	}

	[TestMethod]
	public void Cast_PredicateString_ThrowsInvalidCastException()
	{
		// Arrange & Act & Assert
		Assert.ThrowsExactly<InvalidCastException>([ExcludeFromCodeCoverage]() => { FuncConverter.Cast<ValueTuple, bool, Predicate<string>>(MyFunc); });

		return;

		[ExcludeFromCodeCoverage]
		static bool MyFunc(ValueTuple _) => false;
	}

	[TestMethod]
	public void Cast_FuncString_ReturnsExpectedValue()
	{
		// Arrange
		var f = FuncConverter.Cast<ValueTuple, string, Func<string>>(MyFunc);

		// Act
		var result = f();

		// Assert
		Assert.AreEqual(expected: "test", result);

		return;

		static string MyFunc(ValueTuple _) => "test";
	}

	[TestMethod]
	public void Cast_FuncStringString_ReturnsExpectedValue()
	{
		// Arrange
		var f = FuncConverter.Cast<string, string, Func<string, string>>(MyFunc);

		// Act
		var result = f("test");

		// Assert
		Assert.AreEqual(expected: "test", result);

		return;

		static string MyFunc(string v) => v;
	}

	[TestMethod]
	public void Cast_FuncObjectString_ThrowsArgumentException()
	{
		// Arrange & Act & Assert
		Assert.ThrowsExactly<ArgumentException>([ExcludeFromCodeCoverage]() => FuncConverter.Cast<string, string, Func<object, string>>(MyFunc));

		return;

		[ExcludeFromCodeCoverage]
		static string MyFunc(string v) => v;
	}

	[TestMethod]
	public void Cast_FuncStringStringString_ReturnsExpectedValue()
	{
		// Arrange
		var f = FuncConverter.Cast<(string, string), string, Func<string, string, string>>(MyFunc);

		// Act
		var result = f(arg1: "a", arg2: "b");

		// Assert
		Assert.AreEqual(expected: "ab", result);

		return;

		static string MyFunc((string v1, string v2) arg) => arg.v1 + arg.v2;
	}

	[TestMethod]
	public void Cast_FuncStringStringStringStringStringStringStringStringStringString_ReturnsExpectedValue()
	{
		// Arrange
		var f = FuncConverter.Cast<(string, string, string, string, string, string, string, string, string), string, Func<string, string, string, string, string, string, string, string, string, string>>(MyFunc);

		// Act
		var result = f(arg1: "1", arg2: "2", arg3: "3", arg4: "4", arg5: "5", arg6: "6", arg7: "7", arg8: "8", arg9: "9");

		// Assert
		Assert.AreEqual(expected: "123456789", result);

		return;

		static string MyFunc((string v1, string v2, string v3, string v4, string v5, string v6, string v7, string v8, string v9) arg) =>
			arg.v1 + arg.v2 + arg.v3 + arg.v4 + arg.v5 + arg.v6 + arg.v7 + arg.v8 + arg.v9;
	}

	[TestMethod]
	public void Cast_OfTwoDelegatesOfTheSameTypes_CallsEachItsOwn()
	{
		// Arrange
		var first = FuncConverter.Cast<(int, int), int, Func<int, int, int>>(static arg => arg.Item1 + arg.Item2);
		var second = FuncConverter.Cast<(int, int), int, Func<int, int, int>>(static arg => arg.Item1 * arg.Item2);

		// Act & Assert
		Assert.AreEqual(expected: 7, first(arg1: 3, arg2: 4));
		Assert.AreEqual(expected: 12, second(arg1: 3, arg2: 4));
	}

	[TestMethod]
	public void Cast_ThatFailed_FailsInTheSameWayAgain()
	{
		// Arrange & Act & Assert
		for (var i = 0; i < 2; i ++)
		{
			Assert.ThrowsExactly<InvalidCastException>([ExcludeFromCodeCoverage] static () => { FuncConverter.Cast<int, bool, Predicate<string>>(static _ => false); });
		}
	}

#if NET
	[TestMethod]
	public void Cast_OfTheSameTypesAgain_CompilesNothing()
	{
		// Arrange
		Func<(int, long), string> func = static arg => arg.Item1 + "-" + arg.Item2;
		FuncConverter.Cast<(int, long), string, Func<int, long, string>>(func);
		FuncConverter.Cast<(int, long), string, Func<int, long, string>>(func);

		// Act
		var before = GC.GetAllocatedBytesForCurrentThread();

		for (var i = 0; i < 100; i ++)
		{
			FuncConverter.Cast<(int, long), string, Func<int, long, string>>(func);
		}

		var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		// Assert
		Assert.IsLessThan(upperBound: 100_000L, allocated, message: "Every scope casts its delegates: the wrapper is compiled once for a pair of types, not for every cast.");
	}
#endif
}