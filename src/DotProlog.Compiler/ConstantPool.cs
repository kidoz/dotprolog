using DotProlog.Runtime;

namespace DotProlog.Compiler;

/// <summary>Deduplicates constants as they are added to a program's constant pool.</summary>
internal sealed class ConstantPool
{
    private readonly BytecodeProgram _program;
    private readonly ReloadCodeCache? _published;
    private readonly Dictionary<Cell, int> _indices = [];

    internal ConstantPool(BytecodeProgram program, ReloadCodeCache? published = null)
    {
        _program = program;
        _published = published;
    }

    // Reclaimable clauses never share their index cache with another clause or pinned code.
    internal void Reset() => _indices.Clear();

    // Sibling clauses can still use earlier slots in this definition. Remove
    // only the entries about to disappear with an unpublished clause.
    internal void ForgetTail(int start)
    {
        for (var i = start; i < _program.ConstantCount; i++)
            _indices.Remove(_program.Constants[i]);
    }

    /// <summary>Returns the pool index of <paramref name="constant"/>, adding it if it is new.</summary>
    internal int IndexOf(Cell constant)
    {
        if (_indices.TryGetValue(constant, out var index))
        {
            return index;
        }

        index = _published?.FindConstant(_program, constant) ?? -1;
        if (index < 0)
            index = _program.AddConstant(constant);
        _indices[constant] = index;
        return index;
    }
}
