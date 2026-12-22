using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace NetSerializer.UnitTests
{
	[TestFixture]
	public class DictionarySerializerTest
	{
		[Serializable]
		public abstract class Base
		{
			public int Shared;
		}

		[Serializable]
		public sealed class DerivedA : Base
		{
			public string Name;
		}

		[Serializable]
		public sealed class DerivedB : Base
		{
			public double Value;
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
			public Dictionary<string, int> Counts;
			public Dictionary<int, Base> Polymorphic;
			public Dictionary<ushort, Point> Structs;
			public Dictionary<int, Dictionary<string, string>> Nested;
			public Dictionary<string, object> Objects;
			public ImmutableDictionary<string, int> Immutable;
		}

		static Serializer MakeSerializer() => new(new[]
		{
			typeof(Holder), typeof(DerivedA), typeof(DerivedB), typeof(Dictionary<int, int>),
			typeof(ImmutableDictionary<int, int>), typeof(int), typeof(string),
		});

		static T RoundTrip<T>(Serializer s, T value)
		{
			var stream = new MemoryStream();
			s.SerializeDirect(stream, value);
			stream.Position = 0;
			s.DeserializeDirect<T>(stream, out var result);
			Assert.That(stream.Position, Is.EqualTo(stream.Length), "Reader must consume exactly what was written");
			return result;
		}

		[Test]
		public void HolderRoundTrips()
		{
			var s = MakeSerializer();
			var value = new Holder
			{
				Counts = new() { ["a"] = 1, ["b"] = -2, [""] = int.MaxValue },
				Polymorphic = new()
				{
					[1] = new DerivedA { Shared = 5, Name = "hi" },
					[2] = new DerivedB { Shared = 6, Value = 1.5 },
					[3] = null,
				},
				Structs = new() { [7] = new Point { X = -1, Y = 2.5f } },
				Nested = new() { [1] = new() { ["x"] = "y" }, [2] = null, [3] = new() },
				Objects = new() { ["i"] = 42, ["s"] = "str", ["n"] = null },
				Immutable = ImmutableDictionary<string, int>.Empty.Add("z", 26).Add("y", 25),
			};

			var back = RoundTrip(s, value);

			Assert.That(back.Counts, Is.EqualTo(value.Counts));
			Assert.That(((DerivedA)back.Polymorphic[1]).Name, Is.EqualTo("hi"));
			Assert.That(back.Polymorphic[1].Shared, Is.EqualTo(5));
			Assert.That(((DerivedB)back.Polymorphic[2]).Value, Is.EqualTo(1.5));
			Assert.That(back.Polymorphic[3], Is.Null);
			Assert.That(back.Structs[7], Is.EqualTo(value.Structs[7]));
			Assert.That(back.Nested[1], Is.EqualTo(value.Nested[1]));
			Assert.That(back.Nested[2], Is.Null);
			Assert.That(back.Nested[3], Is.Empty);
			Assert.That(back.Objects, Is.EqualTo(value.Objects));
			Assert.That(back.Immutable, Is.EquivalentTo(value.Immutable));
		}

		[Test]
		public void NullAndEmptyRoundTrip()
		{
			var s = MakeSerializer();
			Assert.That(RoundTrip(s, (Dictionary<int, int>)null), Is.Null);
			Assert.That(RoundTrip(s, new Dictionary<int, int>()), Is.Empty);
			Assert.That(RoundTrip(s, (ImmutableDictionary<int, int>)null), Is.Null);
			Assert.That(RoundTrip(s, ImmutableDictionary<int, int>.Empty), Is.Empty);
		}

		[Test]
		public void LargeDictionaryRoundTrips()
		{
			var s = MakeSerializer();
			var dict = Enumerable.Range(-5000, 10000).ToDictionary(i => i, i => i * 3);
			Assert.That(RoundTrip(s, dict), Is.EqualTo(dict));
			Assert.That(RoundTrip(s, dict.ToImmutableDictionary()), Is.EquivalentTo(dict));
		}

		[Test]
		public void EntriesAreWrittenInline()
		{
			// Length header (count + 1) followed by key / value with no array type id in between.
			var s = MakeSerializer();
			var stream = new MemoryStream();
			s.SerializeDirect(stream, new Dictionary<int, int> { [1] = 2 });
			Assert.That(stream.ToArray(), Is.EqualTo(new byte[] { 2, 2, 4 }));

			// ImmutableDictionary uses the same format.
			stream = new MemoryStream();
			s.SerializeDirect(stream, ImmutableDictionary<int, int>.Empty.Add(1, 2));
			Assert.That(stream.ToArray(), Is.EqualTo(new byte[] { 2, 2, 4 }));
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
			Assert.Throws<EndOfStreamException>(() => s.DeserializeDirect<Dictionary<int, int>>(stream, out _));
			Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(1_000_000));
		}

		[Test]
		public void TruncatedDataThrows()
		{
			var s = MakeSerializer();
			var stream = new MemoryStream();
			s.SerializeDirect(stream, new Dictionary<int, int> { [1] = 2, [3] = 4 });
			var bytes = stream.ToArray();

			var truncated = new MemoryStream(bytes, 0, bytes.Length - 1);
			Assert.Throws<EndOfStreamException>(() => s.DeserializeDirect<Dictionary<int, int>>(truncated, out _));
		}

		[Test]
		public void DuplicateKeysAreRejected()
		{
			var s = MakeSerializer();
			// Two entries, both with key 1.
			var stream = new MemoryStream(new byte[] { 3, 2, 2, 2, 4 });
			Assert.Throws<ArgumentException>(() => s.DeserializeDirect<Dictionary<int, int>>(stream, out _));
		}
	}
}
