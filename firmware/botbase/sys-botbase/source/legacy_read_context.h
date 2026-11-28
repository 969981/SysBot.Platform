#ifndef BOTBASE_LEGACY_READ_CONTEXT_H
#define BOTBASE_LEGACY_READ_CONTEXT_H
#include <switch.h>
#ifndef BOTBASE_FAST_READS
#define BOTBASE_FAST_READS 0
#endif
#ifndef BOTBASE_MERGE_READS
#define BOTBASE_MERGE_READS 0
#endif
#if BOTBASE_MERGE_READS && !BOTBASE_FAST_READS
#error Merged reads require fast read context
#endif
typedef enum { LEGACY_ABSOLUTE, LEGACY_MAIN, LEGACY_HEAP } LegacyReadBase;
typedef struct { u64 size; s64 finalJump; size_t count; s64 jumps[64]; } LegacyPointerRead;
void legacy_fast_peek(LegacyReadBase,u64,u64,bool);
void legacy_fast_multi(LegacyReadBase,u64*,u64*,size_t);
void legacy_fast_pointer_batch(const LegacyPointerRead*,size_t);
void legacy_safe_poke(LegacyReadBase,u64,u64,const u8*);
void legacy_safe_pointer_poke(const LegacyPointerRead*,const u8*);
void legacy_safe_pointer_query(const s64*,size_t,s64,bool,bool);
#endif
