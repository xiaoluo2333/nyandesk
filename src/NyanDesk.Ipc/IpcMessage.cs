namespace NyanDesk.Ipc;

/// <summary>A decoded IPC message.</summary>
public sealed record IpcMessage(IpcMessageType Type, byte[] Payload);
