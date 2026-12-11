; Unshipped analyzer release
; https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
GPX0001 | Gpx.Async | Error | AsyncCallbackAnalyzer
GPX2002 | Gpx.Notify | Warning | NotifyInRenderAnalyzer
GPX2003 | Gpx.Notify | Error | SelfTriggeringObserverAnalyzer
GPX5003 | Gpx.Lifetime | Error | WindowUsedAfterCloseAnalyzer
GPX5002 | Gpx.Lifetime | Warning | UndisposedSurfaceSourceAnalyzer
GPX5001 | Gpx.Lifetime | Warning | OwnerlessRegistrationAnalyzer
GPX3001 | Gpx.Threading | Error | OffThreadAnalyzer
GPX3002 | Gpx.Threading | Warning | ConfigureAwaitAnalyzer
GPX3003 | Gpx.Threading | Error | BlockingWaitAnalyzer
GPX4001 | Gpx.Async | Warning | CapturedLeaseAnalyzer
GPX4002 | Gpx.Async | Warning | WeakAfterAwaitAnalyzer
GPX4003 | Gpx.Async | Warning | StrongAfterAwaitAnalyzer
GPX4004 | Gpx.Async | Info | WallClockWaitAnalyzer
GPX0101 | Gpx.Keymap | Error | KeystrokeAnalyzer
GPX0102 | Gpx.Keymap | Error | KeyContextAnalyzer
GPX0103 | Gpx.Arguments | Error | RejectedArgumentAnalyzer
GPX8001 | Gpx.Actions | Error | ActionListenerAnalyzer
GPX8002 | Gpx.Actions | Warning | ActionEqualityAnalyzer
GPX8003 | Gpx.Actions | Warning | ActionNameAnalyzer
GPX8004 | Gpx.Globals | Warning | GlobalNeverSetAnalyzer
GPX1001 | Gpx.Ownership | Error | EntityBorrowAnalyzer
GPX1002 | Gpx.Ownership | Error | EntityElementAnalyzer
GPX1005 | Gpx.Ownership | Error | ElementStateBorrowAnalyzer
GPX1006 | Gpx.Ownership | Error | ReleasedEntityAnalyzer
GPX1003 | Gpx.Ownership | Warning | EntityPerRenderAnalyzer
GPX1004 | Gpx.Ownership | Warning | ContextStoredAnalyzer
GPX6006 | Gpx.RenderPhase | Error | MissingElementIdAnalyzer
GPX6001 | Gpx.RenderPhase | Error | FramePhaseAnalyzer
GPX6003 | Gpx.RenderPhase | Error | FramePhaseAnalyzer
GPX6004 | Gpx.RenderPhase | Error | FramePhaseAnalyzer
GPX6005 | Gpx.RenderPhase | Error | FramePhaseAnalyzer
GPX6007 | Gpx.RenderPhase | Warning | RenderRegistrationAnalyzer
GPX7001 | Gpx.Cache | Warning | UseStateInLoopAnalyzer
GPX7002 | Gpx.Cache | Warning | PerFrameHandleAnalyzer
GPX6009 | Gpx.RenderPhase | Warning | DuplicateButtonLabelAnalyzer
GPX6008 | Gpx.RenderPhase | Warning | OverlayWithoutKitRootAnalyzer
GPX7003 | Gpx.Cache | Warning | CachedViewGlobalAnalyzer
GPX2001 | Gpx.Notify | Warning | RenderedStateWithoutNotifyAnalyzer
GPX7004 | Gpx.Cache | Warning | UseStateSameLineAnalyzer
