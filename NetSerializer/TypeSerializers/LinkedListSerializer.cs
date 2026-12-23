using System;
using System.Collections.Generic;
using System.Reflection.Emit;

namespace NetSerializer.TypeSerializers;

/// <summary>
/// Serializes <see cref="LinkedList{T}"/> as varint (count + 1) where 0 means null, then each element.
/// </summary>
internal sealed class LinkedListSerializer : IDynamicTypeSerializer
{
	public bool Handles(Type type)
	{
		return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(LinkedList<>);
	}

	public IEnumerable<Type> GetSubtypes(Type type)
	{
		return [typeof(uint), type.GetGenericArguments()[0]];
	}

	public void GenerateWriterMethod(Serializer serializer, Type type, ILGenerator il)
	{
		// arg0: Serializer, arg1: Stream, arg2: value

		var elemType = type.GetGenericArguments()[0];
		var elemData = serializer.GetIndirectData(elemType);

		// if value == null write 0
		var notNullLabel = il.DefineLabel();
		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Brtrue_S, notNullLabel);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Call, serializer.GetDirectWriter(typeof(uint)));
		il.Emit(OpCodes.Ret);
		il.MarkLabel(notNullLabel);

		// write count + 1
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Callvirt, type.GetProperty("Count")!.GetMethod!);
		il.Emit(OpCodes.Ldc_I4_1);
		il.Emit(OpCodes.Add);
		il.Emit(OpCodes.Call, serializer.GetDirectWriter(typeof(uint)));

		// foreach (var item in value) with the struct enumerator.
		var getEnumerator = type.GetMethod("GetEnumerator", Type.EmptyTypes)!;
		var enumeratorType = getEnumerator.ReturnType;
		var enumeratorLocal = il.DeclareLocal(enumeratorType);

		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Callvirt, getEnumerator);
		il.Emit(OpCodes.Stloc, enumeratorLocal);

		var loopBodyLabel = il.DefineLabel();
		var loopCheckLabel = il.DefineLabel();
		il.Emit(OpCodes.Br, loopCheckLabel);

		il.MarkLabel(loopBodyLabel);

		if (elemData.WriterNeedsInstance)
			il.Emit(OpCodes.Ldarg_0);

		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldloca, enumeratorLocal);
		il.Emit(OpCodes.Call, enumeratorType.GetProperty("Current")!.GetMethod!);
		il.Emit(OpCodes.Call, elemData.WriterMethodInfo);

		il.MarkLabel(loopCheckLabel);
		il.Emit(OpCodes.Ldloca, enumeratorLocal);
		il.Emit(OpCodes.Call, enumeratorType.GetMethod("MoveNext", Type.EmptyTypes)!);
		il.Emit(OpCodes.Brtrue, loopBodyLabel);

		il.Emit(OpCodes.Ret);
	}

	public void GenerateReaderMethod(Serializer serializer, Type type, ILGenerator il)
	{
		// arg0: Serializer, arg1: stream, arg2: out value

		var elemType = type.GetGenericArguments()[0];
		var elemData = serializer.GetIndirectData(elemType);

		// read count + 1
		var lenLocal = il.DeclareLocal(typeof(uint));
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldloca_S, lenLocal);
		il.Emit(OpCodes.Call, serializer.GetDirectReader(typeof(uint)));

		// if len == 0 return null
		var notNullLabel = il.DefineLabel();
		il.Emit(OpCodes.Ldloc_S, lenLocal);
		il.Emit(OpCodes.Brtrue_S, notNullLabel);
		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Ldnull);
		il.Emit(OpCodes.Stind_Ref);
		il.Emit(OpCodes.Ret);
		il.MarkLabel(notNullLabel);

		il.Emit(OpCodes.Ldloc_S, lenLocal);
		il.Emit(OpCodes.Ldc_I4_1);
		il.Emit(OpCodes.Sub);
		il.Emit(OpCodes.Stloc_S, lenLocal);

		// Validate the declared count before allocating. Each element costs a LinkedListNode on top of the element itself.
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldloc_S, lenLocal);
		il.Emit(Helpers.ElementsNeverEmpty(serializer, elemType) ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Sizeof, elemType);
		il.Emit(OpCodes.Ldc_I4, 5 * IntPtr.Size);
		il.Emit(OpCodes.Add);
		il.Emit(OpCodes.Call, typeof(Helpers).GetMethod(nameof(Helpers.ValidateCollectionLength))!);

		var listLocal = il.DeclareLocal(type);
		il.Emit(OpCodes.Newobj, type.GetConstructor(Type.EmptyTypes)!);
		il.Emit(OpCodes.Stloc_S, listLocal);

		var elemLocal = il.DeclareLocal(elemType);
		var idxLocal = il.DeclareLocal(typeof(int));

		il.Emit(OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Stloc_S, idxLocal);

		var loopBodyLabel = il.DefineLabel();
		var loopCheckLabel = il.DefineLabel();
		il.Emit(OpCodes.Br, loopCheckLabel);

		il.MarkLabel(loopBodyLabel);

		if (elemData.ReaderNeedsInstance)
			il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldloca_S, elemLocal);
		il.Emit(OpCodes.Call, Helpers.GetCheckedReader(elemType, elemData));

		il.Emit(OpCodes.Ldloc_S, listLocal);
		il.Emit(OpCodes.Ldloc_S, elemLocal);
		il.Emit(OpCodes.Callvirt, type.GetMethod("AddLast", new[] { elemType })!);
		il.Emit(OpCodes.Pop);

		il.Emit(OpCodes.Ldloc_S, idxLocal);
		il.Emit(OpCodes.Ldc_I4_1);
		il.Emit(OpCodes.Add);
		il.Emit(OpCodes.Stloc_S, idxLocal);

		il.MarkLabel(loopCheckLabel);
		il.Emit(OpCodes.Ldloc_S, idxLocal);
		il.Emit(OpCodes.Ldloc_S, lenLocal);
		il.Emit(OpCodes.Conv_I4);
		il.Emit(OpCodes.Blt, loopBodyLabel);

		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Ldloc_S, listLocal);
		il.Emit(OpCodes.Stind_Ref);
		il.Emit(OpCodes.Ret);
	}
}
