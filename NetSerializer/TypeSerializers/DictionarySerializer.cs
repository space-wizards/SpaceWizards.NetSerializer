/*
 * Copyright 2015 Tomi Valkeinen
 *
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;

namespace NetSerializer.TypeSerializers;

/// <summary>
/// Serializes <see cref="Dictionary{TKey,TValue}"/> and <see cref="ImmutableDictionary{TKey,TValue}"/>.
/// </summary>
/// <remarks>
/// Wire format: varint (count + 1), where 0 means null, then each key followed by its value.
/// </remarks>
sealed class DictionarySerializer : IDynamicTypeSerializer
{
	static readonly MethodInfo ToImmutableMethod =
		typeof(DictionarySerializer).GetMethod(nameof(ToImmutable), BindingFlags.Static | BindingFlags.NonPublic)!;

	public bool Handles(Type type)
	{
		if (!type.IsGenericType)
			return false;

		var genTypeDef = type.GetGenericTypeDefinition();

		return genTypeDef == typeof(Dictionary<,>) || genTypeDef == typeof(ImmutableDictionary<,>);
	}

	public IEnumerable<Type> GetSubtypes(Type type)
	{
		var genArgs = type.GetGenericArguments();
		return new[] { typeof(uint), genArgs[0], genArgs[1] };
	}

	public void GenerateWriterMethod(Serializer serializer, Type type, ILGenerator il)
	{
		// arg0: Serializer, arg1: Stream, arg2: value

		var genArgs = type.GetGenericArguments();
		var kvpType = typeof(KeyValuePair<,>).MakeGenericType(genArgs);
		var keyGetter = kvpType.GetProperty(nameof(KeyValuePair<int, int>.Key))!.GetMethod!;
		var valueGetter = kvpType.GetProperty(nameof(KeyValuePair<int, int>.Value))!.GetMethod!;
		var keyData = serializer.GetIndirectData(genArgs[0]);
		var valueData = serializer.GetIndirectData(genArgs[1]);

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

		// foreach (var kvp in value) with the struct enumerator so nothing is boxed
		var getEnumerator = type.GetMethod("GetEnumerator", Type.EmptyTypes)!;
		var enumeratorType = getEnumerator.ReturnType;
		var enumeratorLocal = il.DeclareLocal(enumeratorType);
		var kvpLocal = il.DeclareLocal(kvpType);

		il.Emit(OpCodes.Ldarg_2);
		il.Emit(OpCodes.Callvirt, getEnumerator);
		il.Emit(OpCodes.Stloc, enumeratorLocal);

		var loopBodyLabel = il.DefineLabel();
		var loopCheckLabel = il.DefineLabel();
		il.Emit(OpCodes.Br, loopCheckLabel);

		il.MarkLabel(loopBodyLabel);
		il.Emit(OpCodes.Ldloca, enumeratorLocal);
		il.Emit(OpCodes.Call, enumeratorType.GetProperty("Current")!.GetMethod!);
		il.Emit(OpCodes.Stloc, kvpLocal);

		if (keyData.WriterNeedsInstance)
			il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldloca, kvpLocal);
		il.Emit(OpCodes.Call, keyGetter);
		il.Emit(OpCodes.Call, keyData.WriterMethodInfo);

		if (valueData.WriterNeedsInstance)
			il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldloca, kvpLocal);
		il.Emit(OpCodes.Call, valueGetter);
		il.Emit(OpCodes.Call, valueData.WriterMethodInfo);

		il.MarkLabel(loopCheckLabel);
		il.Emit(OpCodes.Ldloca, enumeratorLocal);
		il.Emit(OpCodes.Call, enumeratorType.GetMethod("MoveNext", Type.EmptyTypes)!);
		il.Emit(OpCodes.Brtrue, loopBodyLabel);

		// Dictionary's Dispose is a NOOP, ImmutableDictionary's returns memory.
		il.Emit(OpCodes.Ldloca, enumeratorLocal);
		il.Emit(OpCodes.Call, enumeratorType.GetMethod("Dispose", Type.EmptyTypes)!);

		il.Emit(OpCodes.Ret);
	}

	public void GenerateReaderMethod(Serializer serializer, Type type, ILGenerator il)
	{
		// arg0: Serializer, arg1: stream, arg2: out value

		var genArgs = type.GetGenericArguments();
		var keyType = genArgs[0];
		var valueType = genArgs[1];
		var dictType = typeof(Dictionary<,>).MakeGenericType(genArgs);
		var kvpType = typeof(KeyValuePair<,>).MakeGenericType(genArgs);
		var keyData = serializer.GetIndirectData(keyType);
		var valueData = serializer.GetIndirectData(valueType);

		// read count + 1
		var lenLocal = il.DeclareLocal(typeof(uint));
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldloca_S, lenLocal);
		il.Emit(OpCodes.Call, serializer.GetDirectReader(typeof(uint)));

		// if len == 0, return null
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

		// Validate the declared count before allocating. An entry is at least one byte if either half is.
		var neverEmpty = Helpers.ElementsNeverEmpty(serializer, keyType) || Helpers.ElementsNeverEmpty(serializer, valueType);
		il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldloc_S, lenLocal);
		il.Emit(neverEmpty ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Sizeof, kvpType);
		il.Emit(OpCodes.Call, typeof(Helpers).GetMethod(nameof(Helpers.ValidateCollectionLength))!);

		var dictLocal = il.DeclareLocal(dictType);
		il.Emit(OpCodes.Ldloc_S, lenLocal);
		il.Emit(OpCodes.Conv_I4);
		il.Emit(OpCodes.Newobj, dictType.GetConstructor(new[] { typeof(int) })!);
		il.Emit(OpCodes.Stloc_S, dictLocal);

		var keyLocal = il.DeclareLocal(keyType);
		var valueLocal = il.DeclareLocal(valueType);
		var idxLocal = il.DeclareLocal(typeof(int));

		il.Emit(OpCodes.Ldc_I4_0);
		il.Emit(OpCodes.Stloc_S, idxLocal);

		var loopBodyLabel = il.DefineLabel();
		var loopCheckLabel = il.DefineLabel();
		il.Emit(OpCodes.Br, loopCheckLabel);

		il.MarkLabel(loopBodyLabel);

		if (keyData.ReaderNeedsInstance)
			il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldloca_S, keyLocal);
		il.Emit(OpCodes.Call, Helpers.GetCheckedReader(keyType, keyData));

		if (valueData.ReaderNeedsInstance)
			il.Emit(OpCodes.Ldarg_0);
		il.Emit(OpCodes.Ldarg_1);
		il.Emit(OpCodes.Ldloca_S, valueLocal);
		il.Emit(OpCodes.Call, Helpers.GetCheckedReader(valueType, valueData));

		// Add throws on duplicate or null keys, as before.
		il.Emit(OpCodes.Ldloc_S, dictLocal);
		il.Emit(OpCodes.Ldloc_S, keyLocal);
		il.Emit(OpCodes.Ldloc_S, valueLocal);
		il.Emit(OpCodes.Callvirt, dictType.GetMethod("Add", new[] { keyType, valueType })!);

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
		il.Emit(OpCodes.Ldloc_S, dictLocal);
		if (type.GetGenericTypeDefinition() == typeof(ImmutableDictionary<,>))
			il.Emit(OpCodes.Call, ToImmutableMethod.MakeGenericMethod(genArgs));
		il.Emit(OpCodes.Stind_Ref);
		il.Emit(OpCodes.Ret);
	}

	static ImmutableDictionary<TKey, TValue> ToImmutable<TKey, TValue>(Dictionary<TKey, TValue> dict)
	{
		return dict.ToImmutableDictionary();
	}
}
