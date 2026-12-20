using System.Buffers;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace VehicleMapFramework.VMF_HarmonyPatches;

public static class ProjectileInterceptors
{
  private static readonly Action<Projectile, Thing, bool> Impact =
    AccessTools.MethodDelegate<Action<Projectile, Thing, bool>>(AccessTools.Method(typeof(Projectile), "Impact"));
  private static readonly object SkippedInterceptor = new();
  private static readonly Lock RegistrationLock = new();
  private static ProjectileInterceptor[] interceptors = [];

  [ThreadStatic]
  internal static Projectile CurrentPrefixProjectile;

  [ThreadStatic]
  internal static ProjectileInterceptor CurrentPrefix;

  /// <summary>
  /// Registers Harmony-style callbacks for cross-map checks. Supports the original argument names or indices,
  /// __instance, __result, __runOriginal, __state, __exception in finalizers, and ___projectileField.
  /// Postfixes handle their own impacts; a reflected projectile can be intercepted without being destroyed.
  /// Higher priorities run first; dispose the returned registration to remove it.
  /// </summary>
  public static ProjectileInterceptor Register(MethodInfo prefix, MethodInfo postfix, MethodInfo finalizer,
    Predicate<Projectile> condition = null, int priority = Priority.Normal)
  {
    return Add(new ProjectileInterceptor(prefix, null, postfix, null, finalizer, null, condition, priority));
  }

  public static ProjectileInterceptor Register(Delegate prefix, Delegate postfix, Delegate finalizer,
    Predicate<Projectile> condition = null, int priority = Priority.Normal)
  {
    if (new[] { prefix, postfix, finalizer }.Any(callback => callback is not null && callback.GetInvocationList().Length != 1))
      throw new ArgumentException("Multicast callbacks are not supported.");
    return Add(new ProjectileInterceptor(prefix?.Method, prefix?.Target, postfix?.Method, postfix?.Target,
      finalizer?.Method, finalizer?.Target, condition, priority));
  }

  private static ProjectileInterceptor Add(ProjectileInterceptor interceptor)
  {
    lock (RegistrationLock)
    {
      var callbacks = interceptors.ToList();
      var index = callbacks.FindIndex(existing => existing.Priority < interceptor.Priority);
      if (index < 0)
        callbacks.Add(interceptor);
      else
        callbacks.Insert(index, interceptor);
      interceptors = [.. callbacks];
    }
    return interceptor;
  }

  internal static void Remove(ProjectileInterceptor interceptor)
  {
    lock (RegistrationLock)
      interceptors = [.. interceptors.Where(existing => !ReferenceEquals(existing, interceptor))];
  }

  internal static bool Check(Projectile instance, Vector3 lastExactPos, Vector3 newExactPos)
  {
    ProjectileInterceptor[] callbacks;
    lock (RegistrationLock)
      callbacks = interceptors;
    var count = callbacks.Length;
    if (count == 0)
      return CheckVanilla(instance, lastExactPos, newExactPos);

    var context = new ProjectileCallbackContext
    {
      projectile = instance,
      lastExactPos = lastExactPos,
      newExactPos = newExactPos,
      runOriginal = true
    };
    var states = ArrayPool<object>.Shared.Rent(count);
    Array.Fill(states, SkippedInterceptor, 0, count);
    var entered = 0;
    try
    {
      while (entered < count)
      {
        var index = entered++;
        var interceptor = callbacks[index];
        if (!interceptor.ShouldRun(instance))
          continue;
        states[index] = interceptor.DefaultState;
        var previousPrefix = CurrentPrefixProjectile;
        var previousInterceptor = CurrentPrefix;
        CurrentPrefixProjectile = instance;
        CurrentPrefix = interceptor;
        try
        {
          interceptor.Prefix(ref context, ref states[index]);
        }
        finally
        {
          CurrentPrefixProjectile = previousPrefix;
          CurrentPrefix = previousInterceptor;
        }
      }

      if (context.runOriginal)
        context.result = CheckVanilla(instance, context.lastExactPos, context.newExactPos);
      for (var i = 0; i < count; i++)
      {
        if (ReferenceEquals(states[i], SkippedInterceptor))
          continue;
        callbacks[i].Postfix(ref context, ref states[i]);
        context.result |= instance.Destroyed;
      }
    }
    catch (Exception exception)
    {
      context.exception = exception;
    }

    try
    {
      for (var i = entered - 1; i >= 0; i--)
      {
        if (ReferenceEquals(states[i], SkippedInterceptor))
          continue;
        try
        {
          callbacks[i].Finalizer(ref context, ref states[i]);
        }
        catch (Exception exception)
        {
          context.exception = context.exception is null ? exception : new AggregateException(context.exception, exception);
        }
      }
    }
    finally
    {
      ArrayPool<object>.Shared.Return(states, clearArray: true);
    }

    if (context.exception is not null)
      ExceptionDispatchInfo.Capture(context.exception).Throw();
    return context.result;
  }

  private static bool CheckVanilla(Projectile instance, Vector3 lastExactPos, Vector3 newExactPos)
  {
    var list = instance.TargetMapOrMap.listerThings.ThingsInGroup(ThingRequestGroup.ProjectileInterceptor);
    for (var i = 0; i < list.Count; i++)
    {
      if (Patch_CompProjectileInterceptor_CheckIntercept.CheckIntercept(
            list[i].TryGetComp<CompProjectileInterceptor>(), instance, lastExactPos, newExactPos))
      {
        if (!instance.Destroyed)
          Impact(instance, null, true);
        return true;
      }
    }
    return instance.Destroyed;
  }
}

internal struct ProjectileCallbackContext
{
  public Projectile projectile;
  public Vector3 lastExactPos;
  public Vector3 newExactPos;
  public bool result;
  public bool runOriginal;
  public Exception exception;
}

public sealed class ProjectileInterceptor : IDisposable
{
  private readonly Callback prefix;
  private readonly Callback postfix;
  private readonly Callback finalizer;
  private readonly Predicate<Projectile> condition;
  internal int Priority { get; }

  internal ProjectileInterceptor(MethodInfo prefix, object prefixTarget, MethodInfo postfix, object postfixTarget,
    MethodInfo finalizer, object finalizerTarget, Predicate<Projectile> condition, int priority)
  {
    if (prefix is null && postfix is null && finalizer is null)
      throw new ArgumentException("At least one interceptor callback is required.");
    var stateTypes = new[] { prefix, postfix, finalizer }
      .Where(method => method is not null)
      .SelectMany(method => method.GetParameters())
      .Where(parameter => parameter.Name == "__state")
      .Select(parameter => parameter.ParameterType.IsByRef
        ? parameter.ParameterType.GetElementType()
        : parameter.ParameterType)
      .Distinct()
      .ToList();
    if (stateTypes.Count > 1)
      throw new ArgumentException("Interceptor callbacks must use the same __state type.");
    var stateType = stateTypes.FirstOrDefault();
    DefaultState = stateType is { IsValueType: true }
      ? Expression.Lambda<Func<object>>(Expression.Convert(Expression.Default(stateType), typeof(object))).Compile()()
      : null;
    this.prefix = prefix is null ? null : new Callback(prefix, prefixTarget, CallbackKind.Prefix);
    this.postfix = postfix is null ? null : new Callback(postfix, postfixTarget, CallbackKind.Postfix);
    this.finalizer = finalizer is null ? null : new Callback(finalizer, finalizerTarget, CallbackKind.Finalizer);
    this.condition = condition;
    Priority = priority;
  }

  internal bool ShouldRun(Projectile projectile) => condition is null || condition(projectile);
  internal object DefaultState { get; }
  public void Dispose() => ProjectileInterceptors.Remove(this);

  internal void Prefix(ref ProjectileCallbackContext context, ref object state)
  {
    if (prefix is not null && (context.runOriginal || !prefix.HasSideEffects) &&
        prefix.Invoke(ref context, ref state) is false)
      context.runOriginal = false;
  }

  internal void Postfix(ref ProjectileCallbackContext context, ref object state)
  {
    if (postfix?.Invoke(ref context, ref state) is bool result)
      context.result = result;
  }

  internal void Finalizer(ref ProjectileCallbackContext context, ref object state)
  {
    if (finalizer is null)
      return;
    var result = finalizer.Invoke(ref context, ref state);
    if (finalizer.ReturnsException)
      context.exception = (Exception)result;
  }

  private enum CallbackKind { Prefix, Postfix, Finalizer }
  private enum ArgumentKind { Instance, LastExactPos, NewExactPos, Result, RunOriginal, State, Exception, Field }

  private sealed class Callback
  {
    private readonly FastInvokeHandler handler;
    private readonly object target;
    private readonly Argument[] arguments;

    internal bool ReturnsException { get; }
    internal bool HasSideEffects { get; }

    internal Callback(MethodInfo method, object target, CallbackKind kind)
    {
      if ((!method.IsStatic && target is null) || (method.IsStatic && target is not null))
        throw new ArgumentException($"Invalid callback target for {method}.");
      var returnType = method.ReturnType;
      if (returnType != typeof(void) &&
          !((kind is CallbackKind.Prefix or CallbackKind.Postfix) && returnType == typeof(bool)) &&
          !(kind == CallbackKind.Finalizer && returnType == typeof(Exception)))
        throw new ArgumentException($"Unsupported callback return type for {method}.");
      ReturnsException = returnType == typeof(Exception);
      this.target = target;
      var parameters = method.GetParameters();
      var passThrough = kind == CallbackKind.Postfix && returnType == typeof(bool);
      if (passThrough && (parameters.Length == 0 || parameters[0].ParameterType != typeof(bool)))
        throw new ArgumentException($"Pass-through postfix {method} must accept the result as its first argument.");
      arguments =
      [
        .. parameters.Select((parameter, index) => new Argument(parameter, kind, passThrough && index == 0))
      ];
      HasSideEffects = returnType != typeof(void) || parameters.Any(parameter => parameter.ParameterType.IsByRef);
      handler = CreateHandler(method, parameters);
    }

    private static FastInvokeHandler CreateHandler(MethodInfo method, ParameterInfo[] parameters)
    {
      var target = Expression.Parameter(typeof(object), "target");
      var values = Expression.Parameter(typeof(object[]), "values");
      var result = Expression.Variable(typeof(object), "result");
      var variables = new List<ParameterExpression> { result };
      var initialize = new List<Expression>();
      var writeBack = new List<Expression>();
      var callArguments = new Expression[parameters.Length];
      for (var i = 0; i < parameters.Length; i++)
      {
        var type = parameters[i].ParameterType;
        var value = Expression.ArrayAccess(values, Expression.Constant(i));
        if (type.IsByRef)
        {
          type = type.GetElementType();
          var local = Expression.Variable(type!, $"argument{i}");
          variables.Add(local);
          initialize.Add(Expression.Assign(local, Expression.Convert(value, type)));
          writeBack.Add(Expression.Assign(value, Expression.Convert(local, typeof(object))));
          callArguments[i] = local;
        }
        else
        {
          callArguments[i] = Expression.Convert(value, type);
        }
      }

      var instance = method.IsStatic ? null : Expression.Convert(target, method.DeclaringType!);
      var call = Expression.Call(instance, method, callArguments);
      Expression returned = method.ReturnType == typeof(void)
        ? Expression.Block(call, Expression.Constant(null, typeof(object)))
        : Expression.Convert(call, typeof(object));
      initialize.Add(Expression.TryFinally(Expression.Assign(result, returned),
        writeBack.Count == 0 ? Expression.Empty() : Expression.Block(writeBack)));
      initialize.Add(result);
      return Expression.Lambda<FastInvokeHandler>(Expression.Block(variables, initialize), target, values).Compile();
    }

    internal object Invoke(ref ProjectileCallbackContext context, ref object state)
    {
      var values = arguments.Length == 0 ? [] : ArrayPool<object>.Shared.Rent(arguments.Length);
      try
      {
        for (var i = 0; i < arguments.Length; i++)
          values[i] = arguments[i].Read(ref context, state);
        try
        {
          return handler(target, values);
        }
        finally
        {
          for (var i = 0; i < arguments.Length; i++)
            if (arguments[i].byRef)
              arguments[i].Write(ref context, ref state, values[i]);
        }
      }
      finally
      {
        if (arguments.Length != 0)
          ArrayPool<object>.Shared.Return(values, clearArray: true);
      }
    }
  }

  private sealed class Argument
  {
    private readonly ArgumentKind kind;
    private readonly Func<Projectile, object> readField;
    private readonly Action<Projectile, object> writeField;
    internal readonly bool byRef;

    internal Argument(ParameterInfo parameter, CallbackKind callbackKind, bool passThrough)
    {
      byRef = parameter.ParameterType.IsByRef;
      var type = byRef ? parameter.ParameterType.GetElementType() : parameter.ParameterType;
      kind = passThrough ? ArgumentKind.Result : parameter.Name switch
      {
        "__instance" => ArgumentKind.Instance,
        "lastExactPos" or "__0" => ArgumentKind.LastExactPos,
        "newExactPos" or "__1" => ArgumentKind.NewExactPos,
        "__result" => ArgumentKind.Result,
        "__runOriginal" => ArgumentKind.RunOriginal,
        "__state" => ArgumentKind.State,
        "__exception" when callbackKind == CallbackKind.Finalizer => ArgumentKind.Exception,
        not null when parameter.Name.StartsWith("___", StringComparison.Ordinal) => ArgumentKind.Field,
        _ => throw new ArgumentException($"Unsupported callback argument {parameter.Name}.")
      };

      Type expectedType;
      switch (kind)
      {
        case ArgumentKind.Instance:
          if (byRef)
            throw new ArgumentException("__instance cannot be passed by reference.");
          expectedType = typeof(Projectile);
          break;
        case ArgumentKind.LastExactPos:
        case ArgumentKind.NewExactPos:
          expectedType = typeof(Vector3);
          break;
        case ArgumentKind.Result:
          expectedType = typeof(bool);
          break;
        case ArgumentKind.RunOriginal:
          if (byRef)
            throw new ArgumentException("__runOriginal cannot be passed by reference.");
          expectedType = typeof(bool);
          break;
        case ArgumentKind.Exception:
          expectedType = typeof(Exception);
          break;
        case ArgumentKind.Field:
          var field = AccessTools.Field(typeof(Projectile), parameter.Name![3..])
                      ?? throw new MissingFieldException(typeof(Projectile).FullName, parameter.Name[3..]);
          expectedType = field.FieldType;
          var projectile = Expression.Parameter(typeof(Projectile), "projectile");
          var fieldAccess = Expression.Field(projectile, field);
          readField = Expression.Lambda<Func<Projectile, object>>(Expression.Convert(fieldAccess, typeof(object)), projectile)
            .Compile();
          if (byRef)
          {
            if (field.IsInitOnly)
              throw new ArgumentException($"Field {field} cannot be passed by reference.");
            var value = Expression.Parameter(typeof(object), "value");
            writeField = Expression.Lambda<Action<Projectile, object>>(
              Expression.Assign(fieldAccess, Expression.Convert(value, expectedType)), projectile, value).Compile();
          }
          break;
        case ArgumentKind.State:
        default:
          expectedType = type;
          break;
      }
      if (byRef ? type != expectedType : !type!.IsAssignableFrom(expectedType))
        throw new ArgumentException($"Callback argument {parameter.Name} has an incompatible type.");
    }

    internal object Read(ref ProjectileCallbackContext context, object state)
    {
      return kind switch
      {
        ArgumentKind.Instance => context.projectile,
        ArgumentKind.LastExactPos => context.lastExactPos,
        ArgumentKind.NewExactPos => context.newExactPos,
        ArgumentKind.Result => context.result,
        ArgumentKind.RunOriginal => context.runOriginal,
        ArgumentKind.State => state,
        ArgumentKind.Exception => context.exception,
        ArgumentKind.Field => readField(context.projectile),
        _ => throw new InvalidOperationException()
      };
    }

    internal void Write(ref ProjectileCallbackContext context, ref object state, object value)
    {
      switch (kind)
      {
        case ArgumentKind.LastExactPos: context.lastExactPos = (Vector3)value; break;
        case ArgumentKind.NewExactPos: context.newExactPos = (Vector3)value; break;
        case ArgumentKind.Result: context.result = (bool)value; break;
        case ArgumentKind.RunOriginal: context.runOriginal = (bool)value; break;
        case ArgumentKind.State: state = value; break;
        case ArgumentKind.Exception: context.exception = (Exception)value; break;
        case ArgumentKind.Field: writeField(context.projectile, value); break;
        case ArgumentKind.Instance:
        default: throw new InvalidOperationException("Unsupported by-reference callback argument.");
      }
    }
  }
}
