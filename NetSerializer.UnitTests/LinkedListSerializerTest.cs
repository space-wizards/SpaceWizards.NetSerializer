using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace NetSerializer.UnitTests
{
	[TestFixture]
	public class LinkedListSerializerTest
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
			public LinkedList<int> Ints;
			public LinkedList<string> Strings;
			public LinkedList<Base> Polymorphic;
			public LinkedList<int> Null;
		}

		static Serializer MakeSerializer() => new(new[] { typeof(Holder), typeof(Derived), typeof(LinkedList<int>) });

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
		public void HolderRoundTripsInOrder()
		{
			var s = MakeSerializer();
			var value = new Holder
			{
				Ints = new(new[] { 3, 1, 2, 1 }),
				Strings = new(new[] { "a", null, "" }),
				Polymorphic = new(new Base[] { new Derived { Shared = 1, Name = "d" }, null }),
			};

			var back = RoundTrip(s, value);

			Assert.That(back.Ints, Is.EqualTo(value.Ints));
			Assert.That(back.Strings, Is.EqualTo(value.Strings));
			Assert.That(((Derived)back.Polymorphic.First!.Value).Name, Is.EqualTo("d"));
			Assert.That(back.Polymorphic.Last!.Value, Is.Null);
			Assert.That(back.Null, Is.Null);
		}

		[Test]
		public void EmptyAndLargeRoundTrip()
		{
			var s = MakeSerializer();
			Assert.That(RoundTrip(s, new LinkedList<int>()), Is.Empty);

			var large = new LinkedList<int>(Enumerable.Range(0, 10000));
			Assert.That(RoundTrip(s, large), Is.EqualTo(large));
		}

		[Test]
		public void ElementsAreWrittenInline()
		{
			var s = MakeSerializer();
			var stream = new MemoryStream();
			s.SerializeDirect(stream, new LinkedList<int>(new[] { 1, 2 }));
			Assert.That(stream.ToArray(), Is.EqualTo(new byte[] { 3, 2, 4 })); // count + 1, zigzag(1), zigzag(2)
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
			Assert.Throws<EndOfStreamException>(() => s.DeserializeDirect<LinkedList<int>>(stream, out _));
			Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(1_000_000));
		}
	}
}
