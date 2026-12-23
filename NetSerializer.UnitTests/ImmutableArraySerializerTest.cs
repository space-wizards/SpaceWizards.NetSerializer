using System;
using System.Collections.Immutable;
using System.IO;
using NUnit.Framework;

namespace NetSerializer.UnitTests;

[TestFixture]
public sealed class ImmutableArraySerializerTest
{
	[Serializable]
	public abstract class Base
	{
		public int Shared;
	}

	[Serializable]
	public sealed class Derived : Base
	{
		public string Name;
	}

	[Serializable]
	public sealed class Holder
	{
		public ImmutableArray<int> Ints;
		public ImmutableArray<string> Strings;
		public ImmutableArray<Base> Polymorphic;
		public ImmutableArray<int> Default;
	}

	static Serializer MakeSerializer() => new(new[] { typeof(Holder), typeof(Derived), typeof(ImmutableArray<int>) });

	static T RoundTrip<T>(Serializer s, T value)
	{
		var stream = new MemoryStream();
		s.SerializeDirect(stream, value);
		stream.Position = 0;
		s.DeserializeDirect<T>(stream, out var result);
		Assert.That(stream.Position, Is.EqualTo(stream.Length), "reader must consume exactly what was written");
		return result;
	}

	[Test]
	public void HolderRoundTrips()
	{
		var s = MakeSerializer();
		var value = new Holder
		{
			Ints = ImmutableArray.Create(1, -2, 300),
			Strings = ImmutableArray.Create("a", null, ""),
			Polymorphic = ImmutableArray.Create<Base>(new Derived { Shared = 1, Name = "d" }, null),
		};

		var back = RoundTrip(s, value);

		Assert.That(back.Ints, Is.EqualTo(value.Ints));
		Assert.That(back.Strings, Is.EqualTo(value.Strings));
		Assert.That(((Derived)back.Polymorphic[0]).Name, Is.EqualTo("d"));
		Assert.That(back.Polymorphic[0].Shared, Is.EqualTo(1));
		Assert.That(back.Polymorphic[1], Is.Null);
		Assert.That(back.Default.IsDefault, Is.True);
	}

	[Test]
	public void DefaultAndEmptyAreDistinct()
	{
		var s = MakeSerializer();
		Assert.That(RoundTrip(s, default(ImmutableArray<int>)).IsDefault, Is.True);

		var empty = RoundTrip(s, ImmutableArray<int>.Empty);
		Assert.That(empty.IsDefault, Is.False);
		Assert.That(empty, Is.Empty);
	}

	[Test]
	public void WrittenLikeItsArrayWithoutTypeId()
	{
		var s = MakeSerializer();
		var stream = new MemoryStream();
		s.SerializeDirect(stream, ImmutableArray.Create(1, 2));
		Assert.That(stream.ToArray(), Is.EqualTo(new byte[] { 3, 2, 4 }));
	}
}
