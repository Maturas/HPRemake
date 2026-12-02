// Headless Ghidra script (PS1 variant of tools/ghidra/DecompileAll.java, same output layout):
// decompile every function to C, one file per function <address>_<name>.c, plus index.tsv.
//
// Usage (via tools\ghidra\decompile.ps1):
//   analyzeHeadless <projDir> <projName> -import <dll> -postScript DecompileAll.java <outDir> [nameFilter]
// nameFilter (optional) is a case-insensitive substring; only matching functions are written.
//@category HPRemake

import java.io.File;
import java.io.PrintWriter;
import java.nio.charset.StandardCharsets;

import ghidra.app.decompiler.DecompInterface;
import ghidra.app.decompiler.DecompileOptions;
import ghidra.app.decompiler.DecompileResults;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.FunctionIterator;

public class PsxDecompileAll extends GhidraScript {

    @Override
    protected void run() throws Exception {
        String[] args = getScriptArgs();
        if (args.length < 1) {
            printerr("usage: DecompileAll.java <outDir> [nameFilter]");
            return;
        }
        File outDir = new File(args[0]);
        outDir.mkdirs();
        String filter = args.length > 1 ? args[1].toLowerCase() : null;

        int renamed = 0;
        println("PsxDecompileAll: named " + renamed + " function bodies after their exported jump stubs");

        DecompInterface ifc = new DecompInterface();
        DecompileOptions opts = new DecompileOptions();
        ifc.setOptions(opts);
        ifc.toggleCCode(true);
        ifc.toggleSyntaxTree(false);
        ifc.openProgram(currentProgram);

        long imageBase = currentProgram.getImageBase().getOffset();
        int ok = 0, failed = 0, skipped = 0;
        try (PrintWriter index = new PrintWriter(new File(outDir, "index.tsv"), StandardCharsets.UTF_8)) {
            index.println("rva\taddress\tname\tsize\tstatus\tfile");
            FunctionIterator it = currentProgram.getFunctionManager().getFunctions(true);
            while (it.hasNext() && !monitor.isCancelled()) {
                Function f = it.next();
                String name = f.getName(true);
                if (filter != null && !name.toLowerCase().contains(filter)) {
                    skipped++;
                    continue;
                }
                long addr = f.getEntryPoint().getOffset();
                String rva = String.format("0x%x", addr - imageBase);
                String safe = name.replaceAll("[^A-Za-z0-9_.~-]", "_");
                if (safe.length() > 120) {
                    safe = safe.substring(0, 120);
                }
                String fileName = String.format("%08x_%s.c", addr, safe);
                DecompileResults res = ifc.decompileFunction(f, 120, monitor);
                String status;
                if (res != null && res.decompileCompleted() && res.getDecompiledFunction() != null) {
                    try (PrintWriter w = new PrintWriter(new File(outDir, fileName), StandardCharsets.UTF_8)) {
                        w.printf("// %s  %s  RVA %s  size %d%n", currentProgram.getName(), name, rva,
                            f.getBody().getNumAddresses());
                        w.print(res.getDecompiledFunction().getC());
                    }
                    status = "ok";
                    ok++;
                } else {
                    status = "fail:" + (res == null ? "null" : res.getErrorMessage().replace('\t', ' ').replace('\n', ' '));
                    fileName = "";
                    failed++;
                }
                index.printf("%s\t0x%x\t%s\t%d\t%s\t%s%n", rva, addr, name, f.getBody().getNumAddresses(), status, fileName);
            }
        } finally {
            ifc.dispose();
        }
        println(String.format("PsxDecompileAll: %d ok, %d failed, %d skipped -> %s", ok, failed, skipped, outDir));
    }

    /**
     * MSVC incremental linking exports each C++ symbol as a 5-byte "JMP body" stub, so the named
     * function is the stub and the real body keeps a default FUN_ name. Copy the stub's name onto
     * its target so the decompiled bodies are searchable by their C++ names.
     */
    private int nameJumpStubTargets() throws Exception {
        int n = 0;
        var fm = currentProgram.getFunctionManager();
        var listing = currentProgram.getListing();
        FunctionIterator it = fm.getFunctions(true);
        while (it.hasNext()) {
            Function stub = it.next();
            if (stub.getName().startsWith("FUN_") || stub.getBody().getNumAddresses() > 8) {
                continue;
            }
            var ins = listing.getInstructionAt(stub.getEntryPoint());
            if (ins == null || !ins.getMnemonicString().equalsIgnoreCase("JMP")) {
                continue;
            }
            var flows = ins.getFlows();
            if (flows.length != 1) {
                continue;
            }
            Function target = fm.getFunctionAt(flows[0]);
            if (target == null || !target.getName().startsWith("FUN_")) {
                continue;
            }
            target.setParentNamespace(stub.getParentNamespace());
            target.setName(stub.getName(), ghidra.program.model.symbol.SourceType.ANALYSIS);
            n++;
        }
        return n;
    }
}
