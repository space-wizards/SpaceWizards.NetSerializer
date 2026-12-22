using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection.Emit;
using System.Runtime.InteropServices;

namespace NetSerializer.TypeSerializers;

/// <summary>
/// Serializes <see cref="ImmutableArray{T}"/>.
/// </summary>
internal sealed class ImmutableArraySerializer : IDynamicTypeSerializer
{
	public bool Handles(Type type)
	{
		return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>);
	}

	public IEnumerable<Type> GetSubtypes(Type type)
	{
		return [type.GetGenericArguments()[0].MakeArrayType()];
	}

	public void GenerateWriterMethod(Serializer serializer, Type type, ILGenerator il)
	{
		// arg0: Serializer, arg1: Stream, arg2: value

		var elementType = type.GetGenericArguments()[0];
		var arrayData = serializer.GetIndirectData(elementType.MakeArrayType());

		if (arrayData.WriterNeedsInstance)
			il.Emit(OpCodes.Ldarg_0);

		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Call, typeof(ImmutableCollectionsMarshal).GetMethod(nameof(ImmutableCollectionsMarshal.AsArray))!
			.MakeGenericMethod(elementType));
		il.Emit(OpCodes.Call, arrayData.WriterMethodInfo);
		il.Emit(OpCodes.Ret);
	}

	public void GenerateReaderMethod(Serializer serializer, Type type, ILGenerator il)
	{
		// arg0: Serializer, arg1: stream, arg2: out value

		var elementType = type.GetGenericArguments()[0];
		var arrayType = elementType.MakeArrayType();
		var arrayData = serializer.GetIndirectData(arrayType);
		var arrayLocal = il.DeclareLocal(arrayType);

		if (arrayData.ReaderNeedsInstance)
			il.Emit(OpCodes.Ldarg_0);

		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldloca_S, arrayLocal);
		il.Emit(OpCodes.Call, Helpers.GetCheckedReader(arrayType, arrayData));

		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Ldloc_S, arrayLocal);
		il.Emit(OpCodes.Call, typeof(ImmutableCollectionsMarshal).GetMethod(nameof(ImmutableCollectionsMarshal.AsImmutableArray))!
			.MakeGenericMethod(elementType));
		il.Emit(OpCodes.Stobj, type);
		il.Emit(OpCodes.Ret);
	}
}
