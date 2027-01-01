"""Run: python -m unittest discover -s tools"""
import tempfile
import unittest
from pathlib import Path

from extract_surface import CORE, ExtractError, WorkingTree, extract

PLAIN_TYPES = """
public enum Command: String { case sessionNew = "session.new" }
public struct ControlArgs: Codable { }
public struct ControlResult: Codable { }
public struct ControlSessionNode: Codable { }
public struct ControlWorkspaceNode: Codable { }
public struct ControlWindowNode: Codable { }
public struct AppSettings: Codable { }
public struct WorkspaceSnapshot: Codable { }
public struct SessionSnapshot: Codable { }
public struct Snapshot: Codable {
    public var version: Int
}
"""

OLD_ACTIONS = """
public enum BuiltinAction: String {
    case newWindow = "new_window", clearStatus = "clear_status"
    public var defaultChord: Chord? {
        switch self {
        case .newWindow: return Chord(mods: [.command, .option], key: "n")
        case .clearStatus: return nil
        }
    }
}
"""

NEW_ACTIONS = """
public enum Action: String {
    case newWindow = "new_window",
         clearStatus = "clear_status"

    case closeSplit, swapPanes
    public var isBindable: Bool {
        switch self {
        case .closeSplit,
             .swapPanes:
            false
        case .newWindow, .clearStatus:
            true
        }
    }
    public var defaultChord: Chord? {
        switch self {
        case .newWindow: return Chord(mods: [.command, .option], key: "n")
        case .closeSplit, .swapPanes, .clearStatus: return nil
        }
    }
}
"""

EXPECTED_ACTIONS = [
    {"swift": "newWindow", "wire": "new_window", "defaultChord": "command+option+n"},
    {"swift": "clearStatus", "wire": "clear_status", "defaultChord": None},
]


class ExtractSurfaceTests(unittest.TestCase):
    def extract_from(self, files: dict[str, str]) -> dict:
        with tempfile.TemporaryDirectory() as root:
            core = Path(root) / CORE
            core.mkdir(parents=True)
            (core / "CustomCommand.swift").write_text('[("AGT_SOCKET", socket)]', encoding="utf-8")
            (core / "Types.swift").write_text(PLAIN_TYPES, encoding="utf-8")
            for name, text in files.items():
                (core / name).write_text(text, encoding="utf-8")
            return extract(WorkingTree(Path(root)))

    def test_reads_actions_from_builtin_action(self):
        surface = self.extract_from({"BuiltinAction.swift": OLD_ACTIONS})
        self.assertEqual(EXPECTED_ACTIONS, surface["keymap"]["actions"])

    def test_reads_only_bindable_actions_from_action(self):
        surface = self.extract_from({"Action.swift": NEW_ACTIONS})
        self.assertEqual(EXPECTED_ACTIONS, surface["keymap"]["actions"])
        self.assertEqual(2, surface["counts"]["builtinActions"])

    def test_ignores_nested_types_with_the_same_name(self):
        nested = """
public enum LogTail {
    public struct Snapshot: Equatable {
        public var lines: [String]
    }
    public enum Action: String {
        case stop
    }
}
"""
        surface = self.extract_from({"Action.swift": NEW_ACTIONS, "LogTail.swift": nested})
        self.assertEqual([{"name": "version", "type": "Int"}], surface["persistence"]["snapshot"])

    def test_ignores_a_nested_type_declared_earlier_in_the_same_file(self):
        nested = """public enum Tail {
    public struct Snapshot: Equatable {
        public var lines: [String]
    }
    public enum Action: String {
        case stop
    }
}
"""
        surface = self.extract_from({"Types.swift": nested + PLAIN_TYPES, "Action.swift": nested + NEW_ACTIONS})
        self.assertEqual([{"name": "version", "type": "Int"}], surface["persistence"]["snapshot"])
        self.assertEqual(EXPECTED_ACTIONS, surface["keymap"]["actions"])

    def test_fails_when_a_top_level_type_is_declared_twice(self):
        with self.assertRaises(ExtractError):
            self.extract_from({"Action.swift": NEW_ACTIONS, "Other.swift": "public struct Snapshot: Codable { }"})


if __name__ == "__main__":
    unittest.main()
