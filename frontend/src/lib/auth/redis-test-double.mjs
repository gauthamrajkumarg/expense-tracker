import { lua, lauxlib, lualib, to_luastring, to_jsstring } from "fengari";

// Runs the production Lua rather than reimplementing the session algorithms.
// Only Redis commands and its clock/expiry behavior are replaced.
export class MemoryRedis {
  values = new Map();
  expires = new Map();
  beforeEval;
  constructor(now) {
    this.now = now;
  }
  command(command, ...args) {
    const key = args[0];
    if (this.expires.get(key) <= this.now()) {
      this.values.delete(key);
      this.expires.delete(key);
    }
    switch (command.toUpperCase()) {
      case "GET":
        return this.values.get(key) ?? null;
      case "EXISTS":
        return this.values.has(key) ? 1 : 0;
      case "SET": {
        if (args.includes("NX") && this.values.has(key)) return null;
        this.values.set(key, args[1]);
        this.expires.set(key, Number(args[args.indexOf("PXAT") + 1]));
        return "OK";
      }
      case "DEL": {
        const removed = this.values.delete(key);
        this.expires.delete(key);
        return Number(removed);
      }
      case "SADD": {
        const set = this.values.get(key) ?? new Set();
        const count = set.size;
        set.add(args[1]);
        this.values.set(key, set);
        return set.size - count;
      }
      case "SREM": {
        const set = this.values.get(key);
        const removed = set?.delete(args[1]) ?? false;
        if (set?.size === 0) {
          this.values.delete(key);
          this.expires.delete(key);
        }
        return Number(removed);
      }
      case "SMEMBERS":
        return [...(this.values.get(key) ?? [])];
      case "PEXPIREAT": {
        if (!this.values.has(key)) return 0;
        const target = Number(args[1]);
        if (args[2] !== "GT" || target > (this.expires.get(key) ?? Infinity)) {
          this.expires.set(key, target);
          return 1;
        }
        return 0;
      }
      case "PTTL":
        return this.expires.has(key) ? this.expires.get(key) - this.now() : -1;
      default:
        throw new Error(`Unsupported Redis command: ${command}`);
    }
  }
  async get(key) {
    return this.command("GET", key);
  }
  async eval(script, { keys, arguments: args }) {
    const hook = this.beforeEval;
    this.beforeEval = undefined;
    if (hook) await hook();
    const state = lauxlib.luaL_newstate();
    lualib.luaL_openlibs(state);
    const push = (value) => {
      if (value === null || value === undefined)
        lua.lua_pushboolean(state, false);
      else if (Array.isArray(value)) {
        lua.lua_newtable(state);
        value.forEach((entry, index) => {
          push(entry);
          lua.lua_rawseti(state, -2, index + 1);
        });
      } else if (typeof value === "number") lua.lua_pushnumber(state, value);
      else lua.lua_pushstring(state, to_luastring(value));
    };
    push(keys);
    lua.lua_setglobal(state, to_luastring("KEYS"));
    push(args);
    lua.lua_setglobal(state, to_luastring("ARGV"));
    lua.lua_newtable(state);
    lua.lua_pushjsfunction(state, () => {
      const params = [];
      for (let i = 1; i <= lua.lua_gettop(state); i++)
        params.push(to_jsstring(lua.lua_tolstring(state, i)));
      push(this.command(...params));
      return 1;
    });
    lua.lua_setfield(state, -2, to_luastring("call"));
    lua.lua_setglobal(state, to_luastring("redis"));
    if (lauxlib.luaL_dostring(state, to_luastring(script)) !== lua.LUA_OK) {
      throw new Error(to_jsstring(lua.lua_tolstring(state, -1)));
    }
    const result =
      lua.lua_type(state, -1) === lua.LUA_TSTRING
        ? to_jsstring(lua.lua_tolstring(state, -1))
        : lua.lua_type(state, -1) === lua.LUA_TBOOLEAN
          ? lua.lua_toboolean(state, -1)
          : lua.lua_tonumber(state, -1);
    lua.lua_close(state);
    return result;
  }
}
