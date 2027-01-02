# Match ILRuntimeTest.TestFramework.ILRuntimeHelper.Init for TestCases.dll.
$testBinders = (@(
    'TestVector3', 'NeoStep13cCLRHost+Pair', 'TestVectorStruct', 'TestVectorStruct2',
    'TestStructA', 'TestStructB', 'Fixed64', 'Fixed64Vector2'
) | ForEach-Object { "ILRuntimeTest.TestFramework.$_" }) -join ';'
$testBinders += ';System.Collections.Generic.KeyValuePair`2[System.UInt32,[ILRuntime.Runtime.Intepreter.ILTypeInstance, ILRuntime]]'
