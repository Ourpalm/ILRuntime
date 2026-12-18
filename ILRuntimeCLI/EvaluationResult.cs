using System.Text.Json.Serialization;

namespace ILRuntimeDebugEngine;

sealed class EvaluationResult(string commandName)
{
    public int schemaVersion => 1;
    public bool ok { get; set; }
    public bool partial { get; set; }
    public string command => commandName;
    public int? session { get; set; }
    public string phase { get; set; } = "input";
    public string execution { get; set; } = "notStarted";
    public string engine { get; set; }
    public object data { get; set; }
    public object output { get; set; } = Array.Empty<object>();
    public object[] diagnostics { get; set; } = [];
    public long durationMs { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string code { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string message { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public object exception { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string[] unavailableAssemblies { get; set; }
    [JsonIgnore] public int Exit => code switch
    {
        null => 0,
        "ARGUMENT" or "EVAL_SCOPE" or "SYNTAX_ERROR" => 2,
        "CONNECTION" => 3,
        "TIMEOUT" => 4,
        "UNSUPPORTED" => 5,
        _ => 1
    };

    public void Fail(Exception error)
    {
        if (phase == "expand") partial = true;
        code ??= error switch
        {
            TimeoutException => "TIMEOUT",
            _ when phase == "input" => "ARGUMENT",
            NotSupportedException when phase == "context" => "UNSUPPORTED",
            EndOfStreamException when phase != "transport" => "PROTOCOL_ERROR",
            IOException or System.Net.Sockets.SocketException => "CONNECTION",
            _ when phase == "transport" && error is ArgumentException or FormatException or OverflowException => "ARGUMENT",
            _ => phase switch
            {
                "context" when error is IndexOutOfRangeException or KeyNotFoundException => "STALE_CONTEXT",
                "metadata" => "METADATA_ERROR",
                "expand" => "EXPAND_ERROR", "result" => "RESULT_ERROR",
                _ => "DEBUG_ERROR"
            }
        };
        if (code == "ARGUMENT") phase = "input";
        message = error.Message;
    }
}
