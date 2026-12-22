/**
 * @name Uncontrolled data used in path expression (System.IO.Abstractions)
 * @description Accessing paths influenced by users can allow an attacker to access unexpected resources.
 *              The standard query's sinks, extended to the file-system interfaces this code writes through.
 * @kind path-problem
 * @problem.severity error
 * @security-severity 7.5
 * @precision high
 * @id synapticlens/cs/path-injection-io-abstractions
 * @tags security
 *       external/cwe/cwe-022
 *       external/cwe/cwe-023
 *       external/cwe/cwe-036
 *       external/cwe/cwe-073
 *       external/cwe/cwe-099
 */

// `cs/path-injection` names its sinks in QL — System.IO's File, Directory, FileStream and StreamWriter — and
// offers no models-as-data hook for more. Every file this code touches goes through System.IO.Abstractions'
// IFileSystem instead, so the standard query has no sink to reach here. This is that query over those sinks,
// with its sources and sanitizers, and one correction to the sanitizers it could not take unchanged.
//
// **A boolean check on a path sanitizes it unless the check is listed as weak**, and the list is System.IO's:
// `File.Exists` and `Directory.Exists` are weak, `IFile.Exists` and `IDirectory.Exists` would not be, and
// `IsNullOrWhitespace` is spelled with a lower-case `s`, so `string.IsNullOrWhiteSpace` — the check this code
// writes before nearly every path it takes — would count as one. Either would end the flow at the first guard,
// which is where every path this code is sent meets one. So the sanitizers are the standard set with its
// `PathCheck` replaced by the same check over a weak list that knows both.
//
// **Two barriers are this repository's own.** A value handed to `SynapticLens.Api.LocalUserPath` is the local
// user's own choice of path, declared so at the endpoint that receives it; that type's documentation states the
// trust boundary, and the declaration is per value, so a request path that reaches a file call without it still
// alerts. A name reduced to its leaf by `IPath.GetFileName` holds no separator, so joined to a folder it names
// something in that folder — or, as `..`, the folder's parent itself, never a file in or beyond it.
// `CodeQLBarriersNameRealTypesTests` fails if a type named in a `hasFullyQualifiedName` pair here stops existing.
import csharp
private import semmle.code.csharp.controlflow.Guards
private import semmle.code.csharp.security.dataflow.TaintedPathQuery as Standard

/** A path argument to a member of one of System.IO.Abstractions' file-system interfaces. */
class IoAbstractionsPathSink extends DataFlow::ExprNode {
  IoAbstractionsPathSink() {
    exists(Call call, string type |
      call.getTarget().getDeclaringType().hasFullyQualifiedName("System.IO.Abstractions", type) and
      type =
        [
          "IFile", "IDirectory", "IFileStreamFactory", "IFileInfoFactory", "IDirectoryInfoFactory",
          "IFileSystemWatcherFactory"
        ]
    |
      this.getExpr() =
        call.getArgumentForName([
            "path", "fileName", "sourceFileName", "destFileName", "destinationFileName",
            "destinationBackupFileName", "sourceDirName", "destDirName"
          ])
    )
  }
}

/** A check that says nothing about where a path leads: the standard list, completed. */
private class WeakGuard extends Guard {
  WeakGuard() {
    exists(MethodCall mc, Method m | this = mc and mc.getTarget() = m |
      m.getName() = ["StartsWith", "EndsWith", "IsNullOrEmpty", "IsNullOrWhitespace", "IsNullOrWhiteSpace"]
      or
      m.getName() = "Exists" and
      m.getDeclaringType()
          .hasFullyQualifiedName(["System.IO", "System.IO.Abstractions"],
            ["File", "Directory", "IFile", "IDirectory"])
    )
    or
    this.controlsNode(_, _, any(GuardValue nv | nv.isNullness(_)))
    or
    this.(LogicalOperation).getAnOperand() instanceof WeakGuard
  }
}

/** The standard `PathCheck`, over the completed weak list. */
private class PathCheck extends DataFlow::ExprNode {
  PathCheck() {
    exists(Guard g, GuardValue v |
      g = this.(GuardedDataFlowNode).getAGuard(_, v) and
      exists(v.asBooleanValue()) and
      not g instanceof WeakGuard
    )
  }
}

/** An argument to `LocalUserPath`, which declares a request value the local user's own choice of path. */
private class LocalUserPathBarrier extends DataFlow::ExprNode {
  LocalUserPathBarrier() {
    exists(Call call |
      call.getTarget().getDeclaringType().hasFullyQualifiedName("SynapticLens.Api", "LocalUserPath") and
      this.getExpr() = call.getAnArgument()
    )
  }
}

/** A path reduced to its leaf, which cannot climb out of the folder it is joined to. */
private class LeafNameBarrier extends DataFlow::ExprNode {
  LeafNameBarrier() {
    exists(MethodCall mc | this.getExpr() = mc |
      mc.getTarget().getName() = "GetFileName" and
      mc.getTarget().getDeclaringType().hasFullyQualifiedName("System.IO.Abstractions", "IPath")
    )
  }
}

private module Config implements DataFlow::ConfigSig {
  predicate isSource(DataFlow::Node source) { source instanceof Standard::Source }

  predicate isSink(DataFlow::Node sink) { sink instanceof IoAbstractionsPathSink }

  predicate isBarrier(DataFlow::Node node) {
    node instanceof Standard::Sanitizer and not node instanceof Standard::PathCheck
    or
    node instanceof PathCheck
    or
    node instanceof LocalUserPathBarrier
    or
    node instanceof LeafNameBarrier
  }
}

private module Flow = TaintTracking::Global<Config>;

import Flow::PathGraph

from Flow::PathNode source, Flow::PathNode sink
where Flow::flowPath(source, sink)
select sink.getNode(), source, sink, "This path depends on a $@.", source.getNode(),
  "user-provided value"
