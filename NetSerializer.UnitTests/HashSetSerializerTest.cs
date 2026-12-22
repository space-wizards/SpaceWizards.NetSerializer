using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace NetSerializer.UnitTests;

[TestFixture]
public sealed class HashSetSerializerTest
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
	public struct Point
	{
		public int X;
		public float Y;
	}

	[Serializable]
	public sealed class Holder
	{
		public HashSet<ushort> Ids;
		public HashSet<string> Strings;
		public HashSet<Base> Polymorphic;
		public HashSet<Point> Structs;
		public HashSet<object> Objects;
		public ImmutableHashSet<int> Immutable;
	}

	static Serializer MakeSerializer() => new(new[]
	{
		typeof(Holder), typeof(Derived), typeof(HashSet<int>), typeof(ImmutableHashSet<int>), typeof(int),
		typeof(string),
	});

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
			Ids = new() { 0, 1, 300, ushort.MaxValue },
			Strings = new() { "one", null, "" },
			Polymorphic = new() { new Derived { Shared = 3, Name = "d" }, null },
			Structs = new() { new Point { X = 1, Y = 2 }, new Point { X = -3, Y = 0.5f } },
			Objects = new() { 42, "str", null },
			Immutable = ImmutableHashSet.Create(4, 5),
		};

		var back = RoundTrip(s, value);

		Assert.That(back.Ids, Is.EquivalentTo(value.Ids));
		Assert.That(back.Strings, Is.EquivalentTo(value.Strings));
		Assert.That(back.Polymorphic.OfType<Derived>().Single().Name, Is.EqualTo("d"));
		Assert.That(back.Polymorphic.OfType<Derived>().Single().Shared, Is.EqualTo(3));
		Assert.That(back.Polymorphic, Does.Contain(null));
		Assert.That(back.Structs, Is.EquivalentTo(value.Structs));
		Assert.That(back.Objects, Is.EquivalentTo(value.Objects));
		Assert.That(back.Immutable, Is.EquivalentTo(value.Immutable));
	}

	[Test]
	public void NullAndEmptyRoundTrip()
	{
		var s = MakeSerializer();
		Assert.That(RoundTrip(s, (HashSet<int>)null), Is.Null);
		Assert.That(RoundTrip(s, new HashSet<int>()), Is.Empty);
		Assert.That(RoundTrip(s, (ImmutableHashSet<int>)null), Is.Null);
		Assert.That(RoundTrip(s, ImmutableHashSet<int>.Empty), Is.Empty);
	}

	[Test]
	public void LargeSetRoundTrips()
	{
		var s = MakeSerializer();
		var set = new HashSet<int>(Enumerable.Range(0, 10000).Select(i => i * 7));
		Assert.That(RoundTrip(s, set), Is.EquivalentTo(set));
		Assert.That(RoundTrip(s, set.ToImmutableHashSet()), Is.EquivalentTo(set));
	}

	[Test]
	public void ElementsAreWrittenInline()
	{
		// Length header (count + 1) followed by the elements, with no array type id in between.
		var s = MakeSerializer();
		var stream = new MemoryStream();
		s.SerializeDirect(stream, new HashSet<int> { -1 });
		Assert.That(stream.ToArray(), Is.EqualTo(new byte[] { 2, 1 })); // zigzag(-1) = 1

		// ImmutableHashSet uses the same format.
		stream = new MemoryStream();
		s.SerializeDirect(stream, ImmutableHashSet.Create(-1));
		Assert.That(stream.ToArray(), Is.EqualTo(new byte[] { 2, 1 }));
	}

	[Test]
	public void DeclaringMoreThanStreamHoldsDoesNotAllocate()
	{
		var s = MakeSerializer();
		var stream = new MemoryStream();
		Primitives.WritePrimitive(stream, 100_000_000u + 1);
		stream.Position = 0;

		GC.Collect();
		var before = GC.GetAllocatedBytesForCurrentThread();
		Assert.Throws<EndOfStreamException>(() => s.DeserializeDirect<HashSet<int>>(stream, out _));
		Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(1_000_000));
	}

	[Test]
	public void TruncatedDataThrows()
	{
		var s = MakeSerializer();
		var stream = new MemoryStream();
		s.SerializeDirect(stream, new HashSet<int> { 1, 2, 3 });
		var bytes = stream.ToArray();

		var truncated = new MemoryStream(bytes, 0, bytes.Length - 1);
		Assert.Throws<EndOfStreamException>(() => s.DeserializeDirect<HashSet<int>>(truncated, out _));
	}

	[Test]
	public void DuplicateElementsAreIgnored()
	{
		var s = MakeSerializer();
		var stream = new MemoryStream(new byte[] { 3, 2, 2 });
		s.DeserializeDirect<HashSet<int>>(stream, out var set);
		Assert.That(set, Is.EquivalentTo(new[] { 1 }));
	}
}
