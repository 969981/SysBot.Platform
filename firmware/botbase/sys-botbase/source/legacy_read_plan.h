#ifndef BOTBASE_LEGACY_READ_PLAN_H
#define BOTBASE_LEGACY_READ_PLAN_H
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
typedef bool (*LegacyReadFn)(void*, uint64_t, void*, size_t);
bool legacy_read_size(const uint64_t*,const uint64_t*,size_t,size_t,size_t*);
bool legacy_read_ordered(const uint64_t*,const uint64_t*,size_t,void*,size_t,bool,LegacyReadFn,void*);
bool legacy_pointer_resolve(uint64_t,const int64_t*,size_t,LegacyReadFn,void*,uint64_t*);
#endif
