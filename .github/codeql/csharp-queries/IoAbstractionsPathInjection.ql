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

private module Config implements DataFlow::ConfigSig {
  predicate isSource(DataFlow::Node source) { source instanceof Standard::Source }

  predicate isSink(DataFlow::Node sink) { sink instanceof IoAbstractionsPathSink }

  predicate isBarrier(DataFlow::Node node) {
    node instanceof Standard::Sanitizer and not node instanceof Standard::PathCheck
    or
    node instanceof PathCheck
  }
}

private module Flow = TaintTracking::Global<Config>;

import Flow::PathGraph

from Flow::PathNode source, Flow::PathNode sink
where Flow::flowPath(source, sink)
select sink.getNode(), source, sink, "This path depends on a $@.", source.getNode(),
  "user-provided value"
