// Headless pre-script for a PS-X EXE text image imported with the BinaryLoader:
// args: <entry hex> <gp hex> <code end hex>. Sets the gp register context for the whole image (the PS-X EXE header's
// gp0 is 0 in these games; the start-up code loads gp itself) and marks the entry point as a function.
//@category HPRemake
import java.math.BigInteger;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.lang.Register;

public class PsxEntry extends GhidraScript {
    @Override
    protected void run() throws Exception {
        String[] a = getScriptArgs();
        Address entry = toAddr(Long.parseLong(a[0], 16));
        long gp = Long.parseLong(a[1], 16);
        Register r = currentProgram.getRegister("gp");
        currentProgram.getProgramContext().setValue(r, currentProgram.getMinAddress(),
            currentProgram.getMaxAddress(), BigInteger.valueOf(gp));
        disassemble(entry);
        createFunction(entry, "entry");
        addEntryPoint(entry);
        // Function-pointer tables (game-mode tables, strat opcode handlers): every run of >= 6 consecutive
        // words that point into the code range becomes a set of function entry points.
        long lo = currentProgram.getMinAddress().getOffset();
        long codeEnd = Long.parseLong(a[2], 16);
        long hi = currentProgram.getMaxAddress().getOffset() - 3;
        int made = 0;
        java.util.ArrayList<Long> run = new java.util.ArrayList<>();
        for (long p = codeEnd; p <= hi + 4; p += 4) {
            long v = p <= hi ? (getInt(toAddr(p)) & 0xffffffffL) : 0;
            if (v >= lo && v < codeEnd && (v & 3) == 0) {
                run.add(v);
                continue;
            }
            if (run.size() >= 6) {
                for (long t : run) {
                    Address ta = toAddr(t);
                    if (getFunctionAt(ta) == null) {
                        disassemble(ta);
                        if (createFunction(ta, null) != null) {
                            made++;
                        }
                    }
                }
            }
            run.clear();
        }
        println("PsxEntry: entry at " + entry + " gp=" + Long.toHexString(gp) + ", " + made + " table-target functions");
    }
}
