#!/usr/bin/env python3
"""Read-only, pinned ACNH 3.0.3 pickup research. No runtime hooks or offsets emitted."""
import argparse
import csv
import re
import collections
import hashlib
import json
import struct
import sys
from pathlib import Path

BASE = 0x100000
# Ghidra VAs, not heap addresses. Roles are hypotheses unless separately verified.
TARGETS = {
    0x0242E2CC: "pickup_demo_candidate",
    0x016E49E4: "field_to_inventory_candidate",
    0x026738B0: "player_slot_inventory_dispatch",
    0x02673A50: "inventory_transaction_candidate",
    0x027FAA50: "inventory_insert_or_stack",
    0x0232697C: "eligibility_predicate",
    0x025579BC: "eligibility_consumer",
    0x02582D8C: "player_slot_mapping_candidate",
    0x02583354: "player_object_lookup_candidate",
    0x02332B04: "scene_actor_lookup_candidate",
    0x008FE020: "scene_actor_effect_candidate",
    0x008FE104: "alternate_actor_effect_candidate",
    0x02673DE0: "inventory_success_callback",
    0x02674420: "inventory_post_update",
    0x02674040: "alternate_inventory_callback",
    0x022BBC50: "alternate_item_path",
    0x02546F34: "post_action_predicate",
    0x02374E74: "post_action_dispatch",
    0x022C0670: "field_message_dispatch",
    0x01A50970: "field_system_lookup",
    0x012E5290: "grid_dispatch",
    0x012E5870: "grid_write_notify",
    0x012E4B00: "grid_to_work_snapshot",
    0x012E6150: "work_snapshot_consumer",
    0x02582A24: "session_slot_attribute",
    0x025830C0: "player_object_lookup_with_fallback",
    0x02669DE0: "object_to_manager_index",
    0x02669CC0: "object_to_session_slot",
    0x026EEC4C: "manager_index_to_object",
    0x02582FE0: "session_slot_to_local_index_candidate",
    0x0250B360: "eligible_record_ordinal_to_index",
    0x0277DA10: "valid_field_item_predicate",
    0x02649BF0: "item_acquisition_state_update",
    0x012E5AF4: "field_remove_at_coordinate",
    0x012E5E20: "field_remove_footprint",
    0x011F3520: "field_remove_wrapper",
    0x01A50CB0: "scene_layer_remove_dispatch",
    0x011F3880: "field_place_wrapper",
    0x022C1A90: "planting_state_consumer",
    0x022C04E0: "field_record_scene_dispatch",
    0x022C0370: "field_record_related_state_reset_candidate",
    0x0122A4E0: "field_scene_context_predicate",
    0x02328B10: "actor_state_adjustment_candidate",
    0x022C2B40: "secondary_field_record_scene_dispatch",
    0x022C2CD0: "secondary_field_record_consumer",
    0x022C6780: "neighbor_record_processing",
    0x022C6A80: "derived_neighbor_record_builder",
    0x022AB010: "record_copy_and_action_dispatch",
    0x022C5084: "field_record_flag_update",
    0x022C5210: "field_record_key_lookup_and_flag_update",
    0x022C4210: "field_record_slot_check",
    0x0239324C: "pickup_action_wrapper_entry_candidate",
    0x02393130: "action_context_copy_entry_candidate",
    0x02372704: "actor_action_context_set",
    0x02372864: "actor_action_context_set_if_changed",
    0x03EBB160: "action_state_transition",
    0x03EBAF40: "action_label_registration",
    0x02387054: "player_action_registration",
    0x03EBB268: "action_state_tick",
    0x03EBB114: "action_state_reset_to_default",
    0x03EBAE78: "action_state_dispose",
    0x023B48FC: "player_action_enter_adapter",
    0x023B4928: "player_action_update_adapter",
    0x023B4954: "player_action_exit_adapter",
    0x0242DD78: "pickup_exit_processing",
    0x0242DEA0: "pickup_demo_enter_processing",
    0x0242ED14: "pickup_demo_exit_processing",
    0x0242D8BC: "pickup_exit_item_processing_candidate",
    0x02559330: "player_action_context_message_candidate",
    0x02306630: "pickup_statistics_processing",
    0x02327084: "pickup_special_item_processing",
    0x02326C70: "pickup_item_processing_with_result",
    0x01DB1DF0: "message_queue_enqueue",
    0x02558CE0: "action_context_shadow_update",
    0x0236CBA0: "pickup_alternate_action_context_builder",
    0x0231EDDC: "actor_transition_predicate",
    0x023273F8: "pickup_item_transform",
    0x0264B650: "scene_item_processing_candidate",
    0x025585CC: "action_snapshot_message_builder",
    0x02558820: "action_context_apply_candidate",
    0x01DB1BD0: "channel_two_receive_processing",
    0x01CAB720: "receive_queue_find",
    0x01CAB920: "receive_queue_pop",
    0x01D7F8F4: "receive_fragment_accumulate",
    0x01DAFCB0: "message_buffer_and_receive_coordinator",
    0x01DAFE10: "staging_record_dispatch",
    0x01DB1970: "channel_receive_message_dispatch",
    0x01CABC80: "receive_queue_select",
    0x01CABE80: "receive_queue_discard",
    0x01C9C910: "net_system_manager_construct",
    0x01C9CC70: "net_system_manager_initialize",
    0x01C93860: "peer_table_context_initialize",
    0x01C8A820: "peer_tuple_consumer_validation",
    0x01C8AA20: "peer_tuple_consumer_a",
    0x01C8AD50: "peer_tuple_consumer_b",
    0x01C94E4C: "peer_slot_validity_predicate",
    0x01DD6AB0: "fixed_message_registry_register",
    0x01DE7320: "variable_message_registry_register",
    0x0255F070: "fixed_registry_group_a",
    0x0255F270: "fixed_registry_group_b",
    0x0255F470: "fixed_registry_group_c",
    0x0255FF38: "variable_registry_group_a",
    0x02560138: "variable_registry_group_b",
    0x01D4B980: "variable_registry_initial_group",
    0x01C939D8: "peer_records_reset",
    0x01C93BA0: "peer_records_update_and_commit",
    0x01C94580: "peer_local_slot_resolve",
    0x01E2F188: "fixed_registry_child_d",
    0x02068208: "variable_registry_child_c",
    0x0218818C: "variable_registry_child_d",
    0x02A2D67C: "variable_registry_child_e",
    0x006F91CC: "fixed_registry_child_e",
    0x009C2A9C: "fixed_registry_child_f",
    0x01CA4B40: "peer_update_caller",
    0x01C950BC: "peer_candidate_mismatch_predicate",
    0x00AD8904: "pending_flag_alias_candidate_a",
    0x01189040: "pending_flag_alias_candidate_b",
    0x018DA87C: "fixed_array_owner_a_constructor",
    0x013D6CD0: "fixed_array_owner_b_constructor",
    0x02935420: "fixed_array_owner_e_constructor",
    0x013D8A60: "fixed_array_b_reset",
    0x013D6300: "fixed_array_c_reset",
    0x02971A60: "fixed_array_d_reset",
    0x029377C0: "fixed_array_e_reset",
    0x01D75860: "variable_extension_list_seed",
    0x01DBC4E8: "variable_extension_list_seed_caller",
    0x01D73FA0: "variable_extension_owner_1",
    0x01D7462C: "variable_extension_owner_2",
    0x01D72444: "variable_extension_owner_3",
    0x008A2AB8: "variable_extension_owner_4",
    0x01D75C4C: "variable_extension_owner_5",
    0x014B26A4: "variable_extension_owner_6",
    0x01D74708: "variable_extension_owner_2_init",
    0x01D7251C: "variable_extension_owner_3_init",
    0x008A2B90: "variable_extension_owner_4_init",
    0x01DBCAF0: "fixed_extension_teardown_consumer",
    0x01DAF8E0: "fixed_extension_secondary_registration",
    0x01D7574C: "fixed_extension_owner_destroy_free",
    0x01D75684: "fixed_extension_owner_destroy",
    0x008A2FC8: "extension_payload_callback_candidate",
    0x01D4BAB8: "third_registry_static_prefix",
    0x020D85D4: "third_registry_owner_prefix",
    0x01D7FFB0: "third_registry_global_initializer",
    0x01D74E20: "transfer_owner_category_queue",
    0x007EC1A0: "transfer_owner_pending_identifier_consumer",
    0x007F11C4: "transfer_owner_identifier_request",
    0x007EF180: "transfer_identifier_type_predicate",
    0x007F1730: "transfer_large_data_consumer",
    0x027C1640: "normal_design_copy_and_hash",
    0x027C1B80: "pro_design_flags_and_hash",
    0x007E4920: "design_identifier_object_resolver",
    0x0264E170: "normal_design_object_lookup",
    0x0264E8E0: "pro_design_object_lookup",
    0x00706E58: "design_identifier_enum_initializer",
    0x007E4BB0: "design_resolved_type_predicate",
    0x02561080: "action_message_descriptor_initializer",
    0x02560374: "per_slot_action_message_internal_handler",
    0x02559600: "action_message_state_consumer",
    0x02377260: "actor_action_per_slot_send_caller",
    0x0235B0E0: "actor_action_cache_update_caller",
    0x02559100: "action_cache_refresh_caller",
    0x0251D928: "action_resource_lookup",
    0x0235AD50: "action_snapshot_header_writer",
    0x02543394: "subtype_slot_state_consumer",
    0x02543510: "subtype_slot_block_consumer",
    0x0254410C: "subtype_slot_record_consumer",
    0x02543DDC: "subtype_slot_record_update",
    0x02544858: "subtype_slot_status_consumer",
    0x0242B478: "pickup_enter_handler",
    0x0242B9E8: "pickup_update_handler",
    0x027FA2DC: "inventory_existing_slot_update",
    0x0277B494: "inventory_bounded_slot_write",
    0x027FB5C0: "inventory_full_recovery_first",
    0x027FB8E0: "inventory_full_recovery_second",
    0x02674F70: "inventory_item_ring_metadata",
    0x01AF4104: "inventory_merge_and_remainder",
    0x0369FE54: "item_history_normalize",
    0x036A0730: "item_history_bounded_list_update",
    0x02648C90: "alternate_acquisition_processing",
    0x022BAF28: "field_type_one_record_builder",
    0x022BBADC: "field_type_one_layer_one_caller",
    0x022BB6DC: "field_type_one_alternate_caller",
    0x01392F28: "field_record_action_bridge",
    0x01398524: "field_action_descriptor_constructor",
    0x01395654: "field_action_dispatch_candidate",
    0x013925C4: "field_action_local_or_network_send",
    0x01391D70: "field_transport_registry_descriptor_init",
    0x013922F4: "field_transport_local_payload_dispatch",
    0x01392498: "field_transport_alternate_send",
    0x0139208C: "field_transport_alternate_send_pair",
    0x0139534C: "field_transport_state_send",
    0x01394080: "field_action_slot_constructor",
    0x01393C20: "field_action_slot_array_allocate",
    0x01393458: "field_action_slot_consumer",
    0x01394E84: "field_action_result_consumer",
    0x01394338: "field_action_slot_bind_and_state_register",
    0x01391F64: "field_action_classification_writer",
    0x01396898: "field_action_business_handler_dispatch",
    0x022C8834: "field_coordinate_aux_record_append",
    0x022C89E0: "field_coordinate_aux_record_ack",
    0x01A4F4BC: "field_scene_context_constructor",
    0x026EED64: "player_object_slot_resolver",
    0x02581B00: "player_manager_constructor",
    0x02581A1C: "player_manager_allocate",
    0x0250A6B0: "player_record_allocate",
    0x02509B80: "player_record_reset_both_banks",
    0x0250A000: "player_record_snapshot_reset",
    0x0250B014: "player_record_restore_candidate",
    0x02582400: "player_action_slot_refresh",
    0x00825CA0: "subplayer_record_rebuild",
    0x00824BE0: "shareplay_state_update",
    0x00826090: "subplayer_list_reset",
    0x008134E0: "subplayer_tracking_remove",
    0x00813330: "subplayer_tracking_add",
    0x00812DC0: "subplayer_elapsed_activity_seconds",
    0x008122F0: "player_activity_statistics_flush",
    0x01C94F70: "peer_group_representative_slot",
    0x01CAB2E0: "peer_destination_group_mask_enqueue",
    0x01DB0670: "fixed_registry_peer_send",
    0x0387E200: "network_root_constructor",
    0x0389DA58: "network_root_derived_factory",
    0x0388AB80: "network_member_tuple_replace",
    0x038847A0: "network_member_tuple_consumer",
    0x0388D4F0: "network_member_list_rebuild",
    0x0388DBE0: "network_member_list_sort",
    0x0388DE70: "network_member_remove_rebuild",
    0x0388F4F0: "network_member_readiness_rebuild",
    0x0388E130: "network_member_group_remove",
    0x03894040: "network_member_eligibility",
    0x038987C0: "network_member_callback_buffer_reset",
    0x038930B0: "network_member_ordinal_tuple_check",
    0x0388EE40: "network_member_state_inherit",
    0x0388EAA0: "network_member_slot_swap",
    0x0388F180: "network_member_readiness_begin",
    0x03883BA0: "network_member_state_fanout",
    0x0387EE00: "network_root_child_bind_candidate",
    0x0387E7E0: "network_root_child_clear_candidate_a",
    0x0387F604: "network_root_child_clear_candidate_b",
    0x0387EF10: "network_root_child_68_factory_candidate",
    0x03883970: "network_child_base_constructor",
    0x0389F3B8: "network_member_manager_factory",
    0x0388C7B0: "network_member_manager_initialize",
    0x0389F540: "network_final_ordinal_to_tuple",
    0x0389F100: "network_child_fourth_pool_consumer",
    0x0389F20C: "network_final_type_token_query",
    0x0388E250: "network_manager_event_update_candidate",
    0x0388F7A0: "network_manager_group_query",
    0x0388F840: "network_manager_mask_query",
    0x03885A70: "network_child_event_dispatch",
    0x0389EC60: "network_child_local_tuple_initialization",
    0x03887CA0: "network_event_state4_dispatch",
    0x03887EC0: "network_event_state2_dispatch",
    0x038880B0: "network_event_state3_dispatch",
    0x038882A0: "network_event_state5_batch_dispatch",
    0x002BA790: "identity_container_accessor",
    0x0027147C: "identity_index_key_match_consumer",
    0x002753D0: "identity_record_query_state_consumer",
    0x0389FA60: "identity_key_query_transport_consumer",
    0x0387C92C: "root60_conditional_key_getter",
    0x00223668: "identity_result_gate",
    0x0029B330: "identity_state_classification",
    0x0029BF00: "identity_alternate_key_getter",
    0x002950B4: "identity_key_pair_writer",
    0x002610A0: "identity_key_lookup",
    0x002B43EC: "identity_descriptor_key_accessor",
    0x0029C5B4: "session_identity_notification_dispatch",
    0x002212E4: "session_object_state_gate",
    0x0029D210: "session_identity_key_update",
    0x00294D70: "session_identity_removal_notification",
    0x0023D010: "local_descriptor_identity_update",
    0x0023D7EC: "remote_descriptor_identity_update",
    0x002BA788: "session_descriptor_container_accessor",
    0x0026C89C: "identity_list_accessor",
    0x002B415C: "identity_descriptor_copy",
    0x002415C4: "identity_descriptor_copy_adapter",
    0x0029C204: "session_callback_register",
    0x0387A040: "session_callback_registration_caller",
    0x0387A140: "session_notification_mapper",
    0x0029C25C: "session_callback_unregister",
    0x0387AC90: "session_callback_teardown_caller",
    0x0387B7D0: "mapped_session_event_consumer",
    0x00299698: "session_zero_initializer",
    0x0029C6B4: "session_index_notification_adapter",
    0x002BA324: "session_index_to_key_query",
    0x00298AF4: "session_global_initialization",
    0x03889280: "network_event_second_pool_enqueue",
    0x03889440: "network_event_single_record_copy",
    0x03889A40: "network_event_third_pool_enqueue",
    0x03885F40: "internal_event_012_second_pool_handler",
    0x038867A0: "internal_event_01_first_pool_handler",
    0x038874E0: "internal_event_3_second_pool_handler",
    0x03887AA0: "internal_event_3_first_pool_handler",
    0x03887E88: "internal_event_5_first_pool_handler",
    0x007F1330: "transfer_small_data_consumer",
}
FOCUS = (0x0242E2CC, 0x026738B0, 0x02673A50, 0x02332B04, 0x02673DE0, 0x02674420,
         0x02582D8C, 0x02583354, 0x012E5870, 0x022C0670,
         0x02582A24, 0x025830C0, 0x02669DE0, 0x02669CC0, 0x026EEC4C, 0x02582FE0,
         0x0250B360, 0x0277DA10, 0x02649BF0, 0x012E5AF4, 0x012E5E20,
         0x011F3520, 0x01A50CB0, 0x011F3880, 0x022C1A90, 0x022C04E0, 0x022C0370, 0x0122A4E0, 0x02328B10,
         0x022C2B40, 0x022C2CD0, 0x022C6780, 0x022C6A80, 0x022AB010, 0x022C5084, 0x022C5210, 0x022C4210, 0x0239324C, 0x02393130, 0x02372704, 0x02372864, 0x03EBB160, 0x03EBAF40, 0x02387054, 0x03EBB268, 0x03EBB114, 0x03EBAE78,
         0x023B48FC, 0x023B4928, 0x023B4954, 0x0242DD78, 0x0242DEA0, 0x0242ED14, 0x0242D8BC, 0x02559330, 0x02306630,
         0x02327084, 0x02326C70, 0x01DB1DF0, 0x02558CE0, 0x0236CBA0, 0x0231EDDC, 0x023273F8, 0x0264B650,
         0x025585CC, 0x02558820, 0x01DB1BD0, 0x01CAB720, 0x01CAB920, 0x01D7F8F4,
         0x01DAFCB0, 0x01DAFE10, 0x01DB1970, 0x01CABC80, 0x01CABE80,
         0x01C9C910, 0x01C9CC70, 0x01C93860, 0x01C8A820, 0x01C8AA20, 0x01C8AD50, 0x01C94E4C,
         0x01DD6AB0, 0x01DE7320, 0x0255F070, 0x0255F270, 0x0255F470, 0x0255FF38, 0x02560138, 0x01D4B980, 0x01C939D8, 0x01C93BA0, 0x01C94580,
         0x01E2F188, 0x02068208, 0x0218818C, 0x02A2D67C, 0x006F91CC, 0x009C2A9C, 0x01CA4B40, 0x01C950BC, 0x00AD8904, 0x01189040, 0x018DA87C, 0x013D6CD0, 0x02935420, 0x013D8A60, 0x013D6300, 0x02971A60, 0x029377C0, 0x01D75860, 0x01DBC4E8,
         0x01D73FA0, 0x01D7462C, 0x01D72444, 0x008A2AB8, 0x01D75C4C, 0x014B26A4, 0x01D74708, 0x01D7251C, 0x008A2B90,
         0x01DBCAF0, 0x01DAF8E0, 0x01D7574C, 0x01D75684, 0x008A2FC8,
         0x01D4BAB8, 0x020D85D4, 0x01D7FFB0,
         0x01D74E20, 0x007EC1A0, 0x007F11C4,
         0x007EF180, 0x007F1730, 0x007F1330,
         0x027C1640, 0x027C1B80, 0x007E4920, 0x0264E170, 0x0264E8E0, 0x00706E58, 0x007E4BB0,
         0x02561080, 0x02560374, 0x02559600,
         0x02377260, 0x0235B0E0, 0x02559100,
         0x0251D928, 0x0235AD50, 0x02543394, 0x02543510, 0x0254410C, 0x02543DDC, 0x02544858, 0x0242B478, 0x0242B9E8,
         0x027FA2DC, 0x0277B494, 0x027FB5C0, 0x027FB8E0, 0x02674F70, 0x01AF4104, 0x0369FE54, 0x036A0730, 0x02648C90,
         0x022BAF28, 0x022BBADC, 0x022BB6DC, 0x01392F28, 0x01398524, 0x01395654, 0x013925C4,
         0x01391D70, 0x013922F4, 0x01392498, 0x0139208C, 0x0139534C, 0x01394080, 0x01393C20, 0x01393458, 0x01394E84, 0x01394338, 0x01391F64, 0x01396898, 0x022C8834, 0x022C89E0, 0x01A4F4BC, 0x026EED64, 0x02581B00, 0x02581A1C, 0x0250A6B0, 0x02509B80, 0x0250A000, 0x0250B014, 0x02582400, 0x00825CA0, 0x00824BE0, 0x00826090, 0x008134E0, 0x00813330, 0x00812DC0, 0x008122F0, 0x01C94F70, 0x01CAB2E0, 0x01DB0670, 0x0387E200, 0x0389DA58, 0x0388AB80, 0x038847A0, 0x0388D4F0, 0x0388DBE0, 0x0388DE70, 0x0388F4F0, 0x0388E130, 0x03894040, 0x038987C0, 0x038930B0, 0x0388EE40, 0x0388EAA0, 0x0388F180, 0x03883BA0, 0x0387EE00, 0x0387E7E0, 0x0387F604, 0x0387EF10, 0x03883970, 0x0389F3B8, 0x0388C7B0, 0x0389F540, 0x0389F100, 0x0389F20C, 0x0388E250, 0x0388F7A0, 0x0388F840, 0x03885A70, 0x0389EC60, 0x03887CA0, 0x03887EC0, 0x038880B0, 0x038882A0, 0x002BA790, 0x0027147C, 0x002753D0, 0x0389FA60, 0x0387C92C, 0x00223668, 0x0029B330, 0x0029BF00, 0x002950B4, 0x002610A0, 0x002B43EC, 0x0029C5B4, 0x002212E4, 0x0029D210, 0x00294D70, 0x0023D010, 0x0023D7EC, 0x002BA788, 0x0026C89C, 0x002B415C, 0x002415C4, 0x0029C204, 0x0387A040, 0x0387A140, 0x0029C25C, 0x0387AC90, 0x0387B7D0, 0x00299698, 0x0029C6B4, 0x002BA324, 0x00298AF4, 0x03889280, 0x03889440, 0x03889A40, 0x03885F40, 0x038867A0, 0x038874E0, 0x03887AA0, 0x03887E88)
# These Ghidra data VAs share a page. Page references are candidates only.
CACHE_PAGE_VA = 0x05502000
CACHE_GLOBALS = (0x05502180, 0x05502188, 0x05502190, 0x05502198, 0x055021A0)
EXPECTED_EDGES = ((0x012E54C4, 0x012E5870), (0x012E5FF8, 0x012E5870),
                  (0x012E60D8, 0x012E5870), (0x02673D1C, 0x027FAA50),
                  (0x02583378, 0x02582D8C), (0x01A50D64, 0x012E5AF4),
                  (0x022C1A84, 0x012E5AF4), (0x012E5C84, 0x012E5E20),
                  (0x012E5DC0, 0x012E5E20), (0x022C0970, 0x011F3520),
                  (0x022C065C, 0x022C0670), (0x023932A4, 0x0242E2CC),
                  (0x0242EB84, 0x016E49E4), (0x0242EBDC, 0x026738B0),
                  (0x0242EC1C, 0x02546F34), (0x0242EC40, 0x02374E74))
FIELD_DISPATCH_SITES = (0x022C5810, 0x022C66F0, 0x022C8054, 0x022C8714, 0x022C8E24, 0x022C8FC8, 0x022C90A8, 0x022C90DC)
EXPECTED_EDGES += tuple((site, 0x022C04E0) for site in FIELD_DISPATCH_SITES)
EXPECTED_EDGES += ((0x022C8FD0, 0x022C2B40), (0x022C90B0, 0x022C2B40))
SETTER_CALLS = (
    (0x0231C7BC, 0x02372704, "0x0f", "null"),
    (0x02325430, 0x02372704, "0xda", "null"),
    (0x02325580, 0x02372704, "0x106", "null"),
    (0x0235BFD4, 0x02372704, "0x00", "null"),
    (0x02373B8C, 0x02372704, "dynamic", "null"),
    (0x02419FB0, 0x02372704, "0x0d", "null"),
    (0x0243E204, 0x02372704, "dynamic", "null"),
    (0x02467EE0, 0x02372704, "0xf9", "null"),
    (0x024E2598, 0x02372704, "0x104", "null"),
    (0x0236DEC0, 0x02372864, "0xc9", "null"),
    (0x02373B68, 0x02372864, "dynamic", "null"),
    (0x0248B5C0, 0x02372864, "unresolved", "actor-relative"),
    (0x024C9F84, 0x02372864, "0xa0", "null"),
    (0x024D50F4, 0x02372864, "0x122", "register"),
    (0x0255126C, 0x02372864, "0x14", "null"),
    (0x0255CC58, 0x02372864, "0x11", "null"),
)
EXPECTED_EDGES += tuple((site, dest) for site, dest, _, _ in SETTER_CALLS)
REGISTRATION_ANCHORS = {
    0x02387E44: "6a970510", 0x02387E54: "097d01a9",
    0x02387E60: "154d00a9", 0x02387E64: "0a7d03a9",
    0x02387E68: "097d02a9", 0x02387EA8: "0aa20510",
    0x02387EB4: "c99a0510", 0x02387EB8: "097d01a9",
    0x02387EC0: "699c0510", 0x02387EC4: "154d00a9",
    0x02387EC8: "0a7d03a9", 0x02387ECC: "097d02a9",
    0x02387ED8: "683a40f9", 0x02387EDC: "00e10991",
    0x02387EE4: "17cc6c94",
}
EXPECTED_EDGES += ((0x02393168, 0x0242DD78), (0x02393234, 0x0242DEA0),
                   (0x02393320, 0x0242ED14), (0x02314A94, 0x02387054))
# Original RELR targets and exact 0x2c-byte adapter bodies from V9.
ADAPTER_BODIES = (
    (0x04A80828, 0x023B48FC, "enter", "012441a9280140920a0101aa ea0000b4 0a0440f94005898b680000b4080040f9016961f820001fd6c0035fd6"),
    (0x04A80830, 0x023B4928, "update", "012442a9280140920a0101aa ea0000b4 0a0440f94005898b680000b4080040f9016961f820001fd6c0035fd6"),
    (0x04A80838, 0x023B4954, "exit", "022443a9280140920a0102aa ea0000b4 0a0440f94005898b680000b4080040f9026962f840001fd6c0035fd6"),
)
CONTROLLER_PHASE_ANCHORS = {
    0x03EBB1A0: "280940f9", 0x03EBB1A8: "00013fd6",
    0x03EBB258: "20001fd6", 0x03EBB324: "080540f9",
    0x03EBB328: "00013fd6", 0x03EBB158: "20001fd6",
}
EXPECTED_EDGES += ((0x0242E0BC, 0x025579BC), (0x0242EDD4, 0x026738B0),
                   (0x0242DA2C, 0x023273F8), (0x0242DA40, 0x02327084),
                   (0x0242DA70, 0x02326C70), (0x025595EC, 0x01DB1DF0),
                   (0x0242E9F4, 0x02558CE0), (0x0242EA00, 0x0231EDDC),
                   (0x0242EB08, 0x0236CBA0), (0x0242ED70, 0x016E49E4))
PICKUP_FLAG_ANCHORS = {
    0x0242E0C4: "60000036", 0x0242E0C8: "08011a32",
    0x0242E0D0: "08791912", 0x0242E0D8: "68ce17b9",
    0x0242E194: "087d0653", 0x0242E198: "09010a33",
    0x0242E19C: "69d217b9", 0x0242EAAC: "37033037",
    0x0242EB10: "68d257b9", 0x0242EB1C: "08790912",
    0x0242EB20: "68d217b9", 0x0242ED28: "087841b9",
    0x0242ED30: "48050035", 0x0242ED34: "48fa8252",
    0x0242ED38: "686a6838", 0x0242ED3C: "e8043036",
    0x0242F2B4: "08790912", 0x0242F2B8: "68d217b9",
}
EXPECTED_EDGES += ((0x025587F4, 0x01DB1DF0),)
# Verified from V12 inbound windows. These are callsites, not function entries.
MESSAGE_EDGES = (
    (0x02560AFC, 0x02558820), (0x01D60944, 0x025585CC),
    (0x01DA7C28, 0x025585CC), (0x01DAFD1C, 0x01DB1BD0),
    (0x01DAFD0C, 0x01DB1970), (0x01DAFD30, 0x01DB1970),
    (0x01DB19B0, 0x01CAB720), (0x01DB19D8, 0x01CAB720),
    (0x01DB19F4, 0x01CAB920), (0x01DB1CCC, 0x01D7F8F4),
)
EXPECTED_EDGES += MESSAGE_EDGES
EXPECTED_EDGES += ((0x01C9DC58, 0x01C93860),)
NET_INIT_ANCHORS = {
    0x01C9CAC8: "7fc607f9", 0x01C9DC54: "60c607f9",
    0x01C9DC58: "02d7ff97",
}
REGISTRY_CONSUMER_ANCHORS = {
    0x01DB1A80: "8aae0190", 0x01DB1A84: "4aa11291",
    0x01DB1A88: "4a0540f9", 0x01DB1A8C: "577969f8",
    0x01DB1B68: "a9ae0190", 0x01DB1B6C: "29a12191",
    0x01DB1B70: "290540f9", 0x01DB1B74: "20796af8",
}
REGISTRY_FIELDS = {0x053814A8, 0x053814B0, 0x05385868, 0x05385870}
REGISTRY_REGISTRATION_ANCHORS = {
    0x01DD6AC8: "73a21291", 0x01DD6ACC: "68264029",
    0x01DD6AE8: "2a7928f8", 0x01DD7D60: "09410091",
    0x01DD7D64: "8a25c0d2", 0x01DD7D68: "0a2500a9",
    0x01DE7350: "73a22191", 0x01DE735C: "68264029",
    0x01DE7378: "2a7928f8", 0x01DE8820: "09410091",
    0x01DE8828: "090500f9", 0x01DE8830: "09288052",
}
ACTOR_INSTRUCTION_ANCHORS = {0x023931C0: '68424cf9', 0x023931C4: '68820cf9',
                             0x023932C8: '1f01096b', 0x023932CC: '81000054',
                             0x023932D0: '68065cb9', 0x023932D4: '08050011',
                             0x023932D8: '68061cb9'}
NSO_SHA = "68c7fbeda353f8e4a283eac6a9b99e713e72a327048214bf6a4e7214616b87c1"
ELF_SHA = "145903c25d37a7c90e8818440bcf462b3dca490e11e45cf435605ab00d709664"
BUILD = "ff1d1c05670db6021c85b624a710b96300000000000000000000000000000000"
def sha(data):
    return hashlib.sha256(data).hexdigest()

def direct(word, pc):
    if word & 0x7c000000 != 0x14000000:
        return None
    imm = word & 0x03ffffff
    if imm & 0x02000000:
        imm -= 0x04000000
    return pc + (imm << 2)

def adrp_page(word, pc):
    if word & 0x9f000000 != 0x90000000:
        return None
    imm = ((word >> 5) & 0x7ffff) << 2 | ((word >> 29) & 3)
    if imm & 0x100000:
        imm -= 0x200000
    return (pc & ~0xfff) + (imm << 12)

# Exact immediate decoding; no claim of register provenance or executed path.
ACTOR_OFFSETS = (0x1880, 0x1900)
STATE_PAGE = 0x0547B000
STATE_FIELDS = (0x0547B48C, 0x0547B490, 0x0547B494, 0x0547B6E0)
COPY_SITES = (0x023931C4, 0x0239337C, 0x02393534, 0x023936EC)
INDIRECT_TARGETS = (0x02393130, 0x0239324C, 0x022C04E0, 0x022AB010)

# Static byte anchors, not runtime mutation addresses.
STATE_WRITER_ANCHORS = {
    0x011CA568: "690100b9", 0x012549DC: "282100b9",
    0x022C51D4: "282d0429", 0x022C8F34: "090100b9",
    0x022C8F90: "090100b9", 0x022C91D0: "a0ec7494",
    0x022C91D8: "1fa11139",
}
ACTOR_SOURCE_ANCHORS = {
    0x02372750: "08400cf9",
    0x0231C350: "09410cf9", 0x0231C358: "1f410cf9",
    0x023627AC: "768218b9", 0x02362834: "688218b9",
}
def adr_address(word, pc):
    if word & 0x9f000000 != 0x10000000:
        return None
    imm = ((word >> 5) & 0x7ffff) << 2 | ((word >> 29) & 3)
    return pc + (imm - 0x200000 if imm & 0x100000 else imm)

def scalar_unsigned_store(word):
    if word & 0x3fc00000 != 0x39000000:
        return None
    size = 1 << (word >> 30)
    return ((word >> 10) & 0xfff) * size, size, (word >> 5) & 31

def adjacent_address(word, following, pc):
    page = adrp_page(word, pc)
    if page is None or following & 0xffc00000 != 0x91000000:
        return None
    if (following >> 5) & 31 != word & 31 or word & 31 == 31:
        return None
    return page + ((following >> 10) & 0xfff)

def relative_target(row):
    if row["symbol"] == 0 and row["type"] in (1027, "RELR"):
        return row["addend"]
    return None

def selftest():
    assert direct(0x94000003, 0x100) == 0x10c
    assert direct(0x17ffffff, 0x100) == 0xfc
    assert direct(0xd63f0000, 0x100) is None
    assert direct(0x54000040, 0x100) is None
    assert len(TARGETS) == 294 and len(FOCUS) == 280 and all(x % 4 == 0 for x in TARGETS)
    assert set(FOCUS) <= TARGETS.keys()
    assert adrp_page(0x90000000, 0x1234) == 0x1000
    assert adrp_page(0xb0000000, 0x1234) == 0x2000
    assert adrp_page(0xf0ffffe0, 0x1234) == 0
    assert adrp_page(0x94000000, 0x1234) is None
    assert scalar_unsigned_store(0xf90c8268) == (0x1900, 8, 19)
    assert scalar_unsigned_store(0xf94c4268) is None
    assert scalar_unsigned_store(0x39000000) == (0, 1, 0)
    assert adjacent_address(0x90000008, 0x91125108, 0x1234) == 0x1494
    assert adjacent_address(0x90000008, 0x91125128, 0x1234) is None
    assert relative_target({"symbol": 0, "type": 1027, "addend": 123}) == 123
    assert relative_target({"symbol": 1, "type": 1027, "addend": 123}) is None
    assert relative_target({"symbol": 0, "type": "RELR", "addend": None}) is None
    assert adr_address(0x10000020, 0x1000) == 0x1004
    assert adr_address(0x10ffffe0, 0x1000) == 0xffc
    assert adr_address(0x90000000, 0x1000) is None
    print("pickup decoder synthetic selftest passed")

def run(root, out):
    sys.path.insert(0, str(root / "Scripts"))
    import acnh303_r100_nso_decode as dec
    from acnh303_round11_elf_xref import parse_elf, get_bytes_va
    from capstone import Cs, CS_ARCH_ARM64, CS_MODE_ARM
    elf, nso, mapped, segments, raw, tags, rel = dec.decode(root)
    if (sha(elf), sha(nso), nso[0x40:0x60].hex()) != (ELF_SHA, NSO_SHA, BUILD):
        raise ValueError("pinned input identity mismatch")
    es = parse_elf(elf)
    base = min(s["vaddr"] for s in es) & ~0xfff
    executable = [s for s in es if s["flags"] & 1]
    start, code = mapped[0]
    end = start + len(code)
    if len(code) % 4:
        raise ValueError("unaligned text")
    for off in range(0, len(code), 4096):
        b = code[off:off+4096]
        if get_bytes_va(elf, executable, base + start + off, len(b)) != b:
            raise ValueError("NSO/ELF executable bytes differ")
    cs = Cs(CS_ARCH_ARM64, CS_MODE_ARM)
    def va(x): return f"0x{x + BASE:08X}"
    def window(pc, before=24, after=48):
        lo, hi = max(start, pc-before), min(end, pc+after)
        return [{"va": va(i.address), "rva": hex(i.address), "bytes": bytes(i.bytes).hex(),
                 "mnemonic": i.mnemonic, "operands_rva": i.op_str}
                for i in cs.disasm(code[lo-start:hi-start], lo)]
    targets = {a-BASE: name for a, name in TARGETS.items()}
    if not all(start <= a < end for a in targets):
        raise ValueError("target outside executable segment")
    inbound = collections.defaultdict(list)
    cache_page_refs = []
    actor_store_refs = []
    identity_table_pointer_candidates = []
    registry_address_candidates = []
    registry_pages = {(x-BASE) & ~0xfff for x in REGISTRY_FIELDS}
    pickup_flag_store_refs = []
    function_address_refs = []
    indirect_rvas = {x-BASE for x in INDIRECT_TARGETS}
    indirect_pages = {x & ~0xfff for x in indirect_rvas}
    state_page_refs = []
    state_address_refs = []
    # V48: bounded syntactic references to the network root global / pointer slot.
    # Register ownership is intentionally not asserted across intervening instructions.
    network_root_refs = []
    network_root_store_candidates = []
    root_slots = {0x05AE6A60 - BASE, 0x04BCB7D8 - BASE}
    root_pages = {x & ~0xfff for x in root_slots}
    for idx, (w,) in enumerate(struct.iter_unpack("<I", code)):
        pc = start + idx*4
        dest = direct(w, pc)
        # A bounded syntactic ADRP+ADD/LDR/STR pairing, not reaching definitions.
        if w & 0x9f000000 == 0x90000000:
            page = adrp_page(w, pc)
            if page in root_pages:
                rn = w & 31
                if rn != 31:
                    for step in range(1, 33):
                        site = pc + step*4
                        if site >= end:
                            break
                        follow = struct.unpack_from("<I", code, site-start)[0]
                        if follow & 0xffc00000 not in (0xf9400000, 0xf9000000) or (follow >> 5) & 31 != rn:
                            continue
                        address = page + ((follow >> 10) & 0xfff)*8
                        if address not in root_slots:
                            continue
                        load = bool(follow & 0x00400000)
                        network_root_refs.append({"adrp_va":va(pc),"site_va":va(site),
                            "address_va":va(address),"kind":"load" if load else "store",
                            "distance_instructions":step,"register_provenance_proven":False})
                        if not load or follow & 31 == 31:
                            continue
                        # Direct global load or one extra dereference through the pointer slot.
                        root_loads = [(site, follow & 31)] if address == 0x05AE6A60 - BASE else []
                        if address == 0x04BCB7D8 - BASE:
                            for j in range(1, 9):
                                q = site + j*4
                                if q >= end:
                                    break
                                word = struct.unpack_from("<I", code, q-start)[0]
                                if word & 0xffc00000 == 0xf9400000 and ((word >> 10) & 0xfff) == 0 and (word >> 5) & 31 == follow & 31 and word & 31 != 31:
                                    root_loads.append((q, word & 31))
                        for root_site, root_reg in root_loads:
                            for j in range(1, 13):
                                q = root_site + j*4
                                if q >= end:
                                    break
                                word = struct.unpack_from("<I", code, q-start)[0]
                                if word & 0xffc00000 == 0xf9000000 and ((word >> 10) & 0xfff)*8 == 0x68 and (word >> 5) & 31 == root_reg:
                                    network_root_store_candidates.append({"site_va":va(q),
                                        "root_load_va":va(root_site),"root_reference_va":va(site),
                                        "base_register":root_reg,"value_register":word & 31,
                                        "zero_register_source":word & 31 == 31,
                                        "register_provenance_proven":False,"context":window(q,48,32)})
            if page in registry_pages:
                rn = w & 31
                for step in range(1, 5):
                    if pc + step*4 >= end:
                        break
                    follow = struct.unpack_from("<I", code, idx*4+step*4)[0]
                    address = adjacent_address(w, follow, pc)
                    kind = "ADRP_ADD"
                    if address is None and follow & 0xffc00000 in (0xf9400000, 0xf9000000, 0xb9400000, 0xb9000000) and (follow >> 5) & 31 == rn:
                        scale = 8 if follow & 0x40000000 else 4
                        address = page + ((follow >> 10) & 0xfff)*scale
                        kind = "ADRP_LOAD" if follow & 0x00400000 else "ADRP_STORE"
                    if address is not None and address+BASE in REGISTRY_FIELDS:
                        registry_address_candidates.append({"adrp_va": va(pc), "site_va": va(pc+step*4),
                            "address_va": va(address), "kind": kind,
                            "distance_instructions": step, "context": window(pc, 8, 48)})
        # LDR/STR Xt unsigned immediate at +F88, no base ownership proof.
        if w & 0xffc00000 in (0xf9400000, 0xf9000000) and ((w >> 10) & 0xfff)*8 == 0xf88:
            identity_table_pointer_candidates.append({"site_va": va(pc),
                "kind": "load" if w & 0x00400000 else "store", "base_register": (w >> 5) & 31,
                "value_register": w & 31, "context": window(pc, 24, 32)})
        if w & 0x9f000000 == 0x10000000:
            target = adr_address(w, pc)
            if target in indirect_rvas:
                function_address_refs.append({"site_va": va(pc), "target_va": va(target),
                                              "kind": "ADR", "context": window(pc)})
        elif w & 0x9f000000 == 0x90000000 and adrp_page(w, pc) in indirect_pages and pc+8 <= end:
            target = adjacent_address(w, struct.unpack_from("<I", code, idx*4+4)[0], pc)
            if target in indirect_rvas:
                function_address_refs.append({"site_va": va(pc), "target_va": va(target),
                                              "kind": "ADRP_ADD", "context": window(pc)})
        if w & 0x3fc00000 == 0x39000000:
            offset, size, rn = scalar_unsigned_store(w)
            # Unsigned immediate scalar store whose byte range intersects
            # the flag word. This is not base-register provenance or bit dataflow.
            if offset < 0x17D4 and offset + size > 0x17CC:
                pickup_flag_store_refs.append({"site_va": va(pc), "offset": hex(offset),
                                               "size": size, "base_register": rn,
                                               "context": window(pc, 24, 28)})
            if offset in ACTOR_OFFSETS:
                actor_store_refs.append({"site_va": va(pc), "offset": hex(offset), "size": size,
                                         "base_register": rn, "context": window(pc)})
        if (w & 0x9f000000 == 0x90000000 and adrp_page(w, pc) == STATE_PAGE - BASE):
            state_page_refs.append({"site_va": va(pc), "context": window(pc, 16, 64)})
            if pc+8 <= end:
                following = struct.unpack_from("<I", code, idx*4+4)[0]
                address = adjacent_address(w, following, pc)
                if address is not None and address+BASE in STATE_FIELDS:
                    state_address_refs.append({"site_va": va(pc), "address_va": va(address),
                                               "context": window(pc, 8, 48)})
        if (w & 0x9f000000 == 0x90000000 and
                adrp_page(w, pc) == CACHE_PAGE_VA - BASE):
            cache_page_refs.append({"site_va": va(pc), "page_va": va(CACHE_PAGE_VA - BASE),
                                    "register": w & 31, "context": window(pc, 16, 80)})
        if dest in targets:
            inbound[dest].append({"site_va": va(pc), "target_va": va(dest),
                                 "kind": "BL" if w & 0x80000000 else "B",
                                 "context": window(pc)})
    if not set(COPY_SITES) <= {int(r["site_va"], 16) for r in actor_store_refs if r["offset"] == "0x1900"}:
        raise ValueError("known actor copy stores missing")
    if not any(r["address_va"] == "0x0547B494" for r in state_address_refs):
        raise ValueError("known state-table address pair missing")
    for address, expected in {**STATE_WRITER_ANCHORS, **ACTOR_SOURCE_ANCHORS, **REGISTRATION_ANCHORS}.items():
        off = address - BASE - start
        if code[off:off+4].hex() != expected:
            raise ValueError(f"state/actor anchor mismatch {address:#x}")
    # Raw aligned RVA or slot-relative signed word candidates in non-text segments.
    # These are numeric matches, NOT verified pointers, jump tables or dispatchers.
    raw_value_refs = []
    for seg_start, data in mapped[1:]:
        for off in range(0, len(data)-3, 4):
            slot = seg_start + off
            word = struct.unpack_from("<I", data, off)[0]
            signed = word - 0x100000000 if word & 0x80000000 else word
            for target, kind in ((word, "RVA32"), (slot+signed, "SLOT_REL32")):
                if target in indirect_rvas:
                    raw_value_refs.append({"slot_va": va(slot), "target_va": va(target), "kind": kind})
    # Retain exact callsite sets and instruction windows for argument classification.
    setter_evidence = []
    for dest in (0x02372704, 0x02372864):
        actual = {int(e["site_va"], 16) for e in inbound[dest-BASE]}
        expected = {site for site, target, _, _ in SETTER_CALLS if target == dest}
        if actual != expected:
            raise ValueError(f"setter direct site set changed: {dest:#x}")
    for site, dest, action, argument in SETTER_CALLS:
        rows = window(site-BASE, 0x30, 4)
        arg_rows = [i for i in rows if i["operands_rva"].startswith("x2, ")]
        expected_operand = {"null": "x2, xzr", "actor-relative": "x2, x19, x10",
                            "register": "x2, x22"}[argument]
        if not arg_rows or arg_rows[-1]["operands_rva"] != expected_operand:
            raise ValueError(f"setter argument anchor mismatch: {site:#x}")
        setter_evidence.append({"site_va": va(site-BASE), "target_va": va(dest-BASE),
                                "action_id_candidate": action, "argument_kind": argument,
                                "instructions": rows})
    registration_windows = [
        {"anchor_va": va(site-BASE), "instructions": window(site-BASE, 0x100, 0x180),
         "function_boundary_proven": False}
        for site in (0x02387E44, 0x02387EC0)
    ]
    for row in raw_value_refs:
        slot = int(row["slot_va"], 16)-BASE
        try:
            row["surrounding_bytes"] = raw(slot-16, 36).hex()
        except ValueError:
            row["surrounding_bytes"] = None
    # MOD0 RELA/RELR from original NSO, not raw integer matches.
    relative_refs = {va(target-BASE): [] for target in INDIRECT_TARGETS}
    for slot, row in sorted(rel.items()):
        target = relative_target(row)
        if target is not None and target+BASE in INDIRECT_TARGETS:
            relative_refs[va(target)].append({"slot_va": va(slot), "slot_rva": hex(slot),
                                             "target_va": va(target), "table": row["table"],
                                             "type": row["type"]})
    for site, dest in EXPECTED_EDGES:
        if not any(e["site_va"] == va(site-BASE) and e["kind"] == "BL"
                   for e in inbound[dest-BASE]):
            raise ValueError(f"missing known direct edge {site:#x} -> {dest:#x}")
    # The pickup call is followed by an unconditional B, not a result test.
    # This verifies a local instruction fact, not transaction-wide causality.
    post_call = 0x0242EBE0 - BASE
    post_word = struct.unpack_from("<I", code, post_call-start)[0]
    if post_word & 0xfc000000 != 0x14000000 or direct(post_word, post_call) != 0x0242EC14 - BASE:
        raise ValueError("pickup post-call branch differs")
    for address, expected in ACTOR_INSTRUCTION_ANCHORS.items():
        off = address - BASE - start
        if code[off:off+4].hex() != expected:
            raise ValueError(f'actor instruction anchor mismatch: {address:#x}')
    actual_dispatch_sites = {int(e['site_va'], 16) for e in inbound[0x022C04E0-BASE]}
    if actual_dispatch_sites != set(FIELD_DISPATCH_SITES):
        raise ValueError('field dispatcher direct sites changed')
    caller_windows = [
        {"callsite_va": va(site-BASE), "instructions": window(site-BASE, 0x180, 0x100),
         "function_boundary_proven": False}
        for site in (0x023932A4, 0x022C065C) + FIELD_DISPATCH_SITES
    ]
    # Bounded linear regions deliberately not called a CFG or function body.
    # Record candidate callsites, stores and indirect calls; no claimed actor binding.
    focus = []
    for a in FOCUS:
        pc = a-BASE
        window_size = 0x1800 if a == 0x022C0670 else (0x1000 if a == 0x0242E2CC else 0x500)
        rows = window(pc, 0, window_size)
        calls, stores, indirect = [], [], []
        for i in rows:
            loc = int(i["rva"], 16)
            dest = direct(int.from_bytes(bytes.fromhex(i["bytes"]), "little"), loc)
            if dest is not None:
                calls.append({"site_va": i["va"], "target_va": va(dest), "kind": i["mnemonic"]})
            if i["mnemonic"].startswith(("str", "stp", "stur", "stlr")):
                stores.append(i)
            if i["mnemonic"] in ("blr", "br"):
                indirect.append(i)
        focus.append({"entry_va": va(pc), "window_bytes": window_size, "instructions": rows,
                      "direct_edges": calls, "store_candidates": stores, "indirect_edges": indirect,
                      "function_boundary_proven": False})
    # Count and expose existing decompiler anchors only, not copy proprietary code.
    source_refs = []
    for address in TARGETS:
        key = f"{address:08x}"
        p = root / "derived/3.0.3/ghidra12.2/c" / key[4:6] / (key + ".c")
        if p.is_file():
            data = p.read_bytes()
            source_refs.append({"va": va(address-BASE), "path": str(p.relative_to(root)),
                                "sha256": sha(data), "bytes": len(data)})
    # Pinned decompiler names and callback fields, independently checked against
    # the 329-name-call cluster. The stores follow each name call, NOT the W1
    # value loaded early for the next call in the pipelined registration code.
    registration_path = root / "derived/3.0.3/ghidra12.2/c/70/02387054.c"
    registration_text = registration_path.read_text(encoding="utf-8")
    name_pattern = r'pcStack_38 = "([^"]+)";\s*local_40 = puVar1;\s*FUN_03ebaf40\([^;]*?,(0x[0-9a-f]+|\d+),&local_40\);'
    names = list(re.finditer(name_pattern, registration_text))
    name_sites = [int(e["site_va"], 16) for e in inbound[0x03EBAF40-BASE]
                  if 0x02387094 <= int(e["site_va"], 16) <= 0x0238F084 and e["kind"] == "BL"]
    if len(names) != 329 or len(name_sites) != 329:
        raise ValueError("player registration count changed")
    action_rows = []
    for i, match in enumerate(names):
        action_id = int(match[2], 0)
        if action_id != i:
            raise ValueError("non-contiguous player action IDs")
        block = registration_text[match.end():names[i+1].start() if i+1 < len(names) else len(registration_text)]
        callbacks = {}
        for n in (2, 4, 6):
            m = re.search(rf'puVar4\[{n}\] = &?(?:FUN|LAB)_([0-9a-f]+);', block)
            if m is None:
                raise ValueError(f"missing callback {n} for action {i:#x}")
            callbacks[n*8] = int(m[1], 16)
        site = name_sites[i]
        # Cross-check exact original string bytes from adjacent code address construction.
        name_bytes = match[1].encode("utf-8") + b"\x00"
        name_address_candidates = []
        for pc in range(site-BASE-0x24, site-BASE-4, 4):
            pair = struct.unpack_from("<II", code, pc-start)
            address = adjacent_address(*pair, pc)
            if address is None:
                continue
            try:
                if raw(address, len(name_bytes)) == name_bytes:
                    name_address_candidates.append(va(address))
            except ValueError:
                pass
        # Search for address construction in the row's own registration block.
        # This is a local materialization check, not a generic dataflow proof.
        lo = site-BASE+4
        hi = (name_sites[i+1] if i+1 < len(name_sites) else 0x0238F0E0)-BASE
        materialized = set()
        for pc in range(lo, hi, 4):
            word = struct.unpack_from("<I", code, pc-start)[0]
            address = adr_address(word, pc)
            if address is not None:
                materialized.add(address+BASE)
            if pc+8 <= hi:
                address = adjacent_address(word, struct.unpack_from("<I", code, pc-start+4)[0], pc)
                if address is not None:
                    materialized.add(address+BASE)
        action_rows.append({"id": i, "id_hex": hex(i), "name": match[1],
                            "name_call_va": va(site-BASE),
                            "callback_10": va(callbacks[16]-BASE),
                            "callback_20": va(callbacks[32]-BASE),
                            "callback_30": va(callbacks[48]-BASE),
                            "name_string_candidates": name_address_candidates,
                            "callback_address_matches": sum(a in materialized for a in callbacks.values()),
                            "runtime_verified": False})
    assert action_rows[0x23]["name"] == "State::cPickup"
    assert action_rows[0x23]["callback_30"] == "0x02393130"
    assert action_rows[0x24]["name"] == "State::cPickupGetDemo"
    assert action_rows[0x24]["callback_20"] == "0x0239324C"
    for i in (0x23, 0x24):
        if not action_rows[i]["name_string_candidates"] or action_rows[i]["callback_address_matches"] != 3:
            raise ValueError("pickup registration byte cross-check failed")
    # The common entry object pointer is distinct from the stored member
    # callbacks. Recover relocation evidence for its first three slots.
    adapter_slots = []
    for offset in (0, 8, 16):
        slot = 0x04A80828 - BASE + offset
        row = rel.get(slot)
        raw_word = struct.unpack("<Q", raw(slot, 8))[0]
        candidate = relative_target(row) if row is not None else None
        adapter_slots.append({"slot_va": va(slot), "raw_word": hex(raw_word),
                              "relocation": row, "relative_target_va": va(candidate) if candidate is not None else None,
                              "target_in_text": candidate is not None and start <= candidate < end,
                              "target_instructions": window(candidate, 0, 0x80) if candidate is not None and start <= candidate < end else []})
    if len(action_rows) != 329 or any(not x["name_string_candidates"] or
                                     x["callback_address_matches"] != 3 for x in action_rows):
        raise ValueError("player registry full source/byte coverage regressed")
    for slot, (expected_slot, target, phase, expected_bytes) in zip(adapter_slots, ADAPTER_BODIES):
        if (slot["slot_va"] != va(expected_slot-BASE) or
                slot["relative_target_va"] != va(target-BASE) or
                slot["relocation"]["table"] != "RELR" or not slot["target_in_text"]):
            raise ValueError(f"adapter relocation mismatch: {phase}")
        if raw(target-BASE, 0x2c) != bytes.fromhex(expected_bytes):
            raise ValueError(f"adapter body mismatch: {phase}")
        slot["phase"] = phase
        slot["body_bytes_verified"] = 0x2c
    for address, expected in CONTROLLER_PHASE_ANCHORS.items():
        if raw(address-BASE, 4).hex() != expected:
            raise ValueError(f"controller phase anchor mismatch: {address:#x}")
    for row in action_rows:
        row["enter_callback"] = row["callback_10"]
        row["update_callback"] = row["callback_20"]
        row["exit_callback"] = row["callback_30"]
    # Bounded windows between consecutive registered callbacks, not CFGs.
    callback_entries = sorted({int(row[key], 16) for row in action_rows
                               for key in ("callback_10", "callback_20", "callback_30")})
    pickup_phase_windows = []
    for row in action_rows[0x22:0x26]:
        for phase in ("enter", "update", "exit"):
            entry = int(row[phase+"_callback"], 16)
            next_entry = next((x for x in callback_entries if x > entry), entry+0x200)
            instructions = window(entry-BASE, 0, min(next_entry-entry, 0x400))
            edges = []
            for ins in instructions:
                pc = int(ins["rva"], 16)
                target = direct(int.from_bytes(bytes.fromhex(ins["bytes"]), "little"), pc)
                if target is not None:
                    edges.append({"site_va": ins["va"], "target_va": va(target), "kind": ins["mnemonic"]})
            pickup_phase_windows.append({"id": row["id"], "name": row["name"], "phase": phase,
                                         "entry_va": va(entry-BASE), "instructions": instructions,
                                         "direct_edges": edges, "function_boundary_proven": False})
    for address, expected in PICKUP_FLAG_ANCHORS.items():
        if raw(address-BASE, 4).hex() != expected:
            raise ValueError(f"pickup flag instruction mismatch: {address:#x}")
    flag_sites = {int(x["site_va"], 16) for x in pickup_flag_store_refs}
    if not {0x0242E0D8, 0x0242E19C, 0x0242EB20, 0x0242F2B8} <= flag_sites:
        raise ValueError("known flag store candidates missing")
    flag_evidence = {
        "anchors_verified": len(PICKUP_FLAG_ANCHORS),
        "immediate_store_candidates": pickup_flag_store_refs,
        "local_update_clear_before_insert": True,
        "exit_tests_same_bit": True,
        "mutual_exclusion_globally_proven": False,
        "insertion_success_proven": False,
        "limitations": "Unsigned immediate scalar STR candidates only; excludes paired, register-offset, SIMD, indirect stores and alias analysis. The bit is cleared before insertion, not a receipt."
    }
    # Conservative bounded-window classification, NOT whole-function dataflow.
    enqueue_sites = inbound[0x01DB1DF0-BASE]
    enqueue_rows = []
    for e in enqueue_sites:
        site = int(e["site_va"], 16)
        preceding = [i for i in e["context"] if int(i["va"], 16) < site
                     and i["operands_rva"].startswith(("w4, ", "x4, "))]
        candidate = preceding[-1] if preceding else None
        length = None
        if candidate and candidate["mnemonic"] == "mov" and candidate["operands_rva"].startswith("w4, #"):
            length = int(candidate["operands_rva"].split("#")[1], 0)
        enqueue_rows.append({"site_va": e["site_va"], "kind": e["kind"],
                             "length_candidate": length,
                             "length_instruction_va": candidate["va"] if candidate else None,
                             "length_instruction": candidate["operands_rva"] if candidate else None,
                             "dataflow_proven": False})
    length_counts = collections.Counter(r["length_candidate"] for r in enqueue_rows
                                       if r["length_candidate"] is not None)
    if len(enqueue_rows) != 588 or any(r["kind"] != "BL" for r in enqueue_rows):
        raise ValueError("enqueue direct site count changed")
    if sum(length_counts.values()) != 549 or len(length_counts) != 27:
        raise ValueError("enqueue bounded classification changed")
    if {r["site_va"] for r in enqueue_rows if r["length_candidate"] == 128} != {"0x025587F4", "0x025595EC"}:
        raise ValueError("128-byte enqueue candidates changed")
    if not any(x["site_va"] == "0x01DB1A0C" and x["kind"] == "load"
               for x in identity_table_pointer_candidates):
        raise ValueError("known identity table pointer load missing")
    message_caller_windows = []
    for site, target in MESSAGE_EDGES:
        instructions = window(site-BASE, 0x100, 0x140)
        message_caller_windows.append({"site_va": va(site-BASE), "target_va": va(target-BASE),
            "instructions": instructions, "function_boundary_proven": False})
    message_handler_evidence = {
        "direct_edges_verified": len(MESSAGE_EDGES),
        "caller_windows": message_caller_windows,
        "identity_table_pointer_candidates": identity_table_pointer_candidates,
        "identity_table_pointer_writers_complete": False,
        "staging_record_consumer_source_confirmed": True,
        "same_enqueue_buffer_proven": False,
        "network_delivery_proven": False,
        "limitations": "LDR/STR unsigned immediate offset candidates only; receiver ownership, pointer initialization, table entry writes, and network identity require separate proof."
    }
    for address, expected in {**NET_INIT_ANCHORS, **REGISTRY_CONSUMER_ANCHORS}.items():
        if raw(address-BASE, 4).hex() != expected:
            raise ValueError(f"net init/registry anchor mismatch: {address:#x}")
    if not {"0x01DB1A84", "0x01DB1B6C"} <= {x["site_va"] for x in registry_address_candidates}:
        raise ValueError("known registry container address pairs missing")
    identity_stores = {x["site_va"] for x in identity_table_pointer_candidates if x["kind"] == "store"}
    if not {"0x01C9CAC8", "0x01C9DC54"} <= identity_stores:
        raise ValueError("known net manager pointer stores missing")
    net_init_evidence = {
        "pointer_init_anchors_verified": len(NET_INIT_ANCHORS),
        "registry_consumer_anchors_verified": len(REGISTRY_CONSUMER_ANCHORS),
        "registry_address_candidates": registry_address_candidates,
        "net_manager_identity_object_initialization_source_confirmed": True,
        "identity_object_size_source_bytes": 0x230,
        "peer_tuple_write_lifecycle_proven": False,
        "registry_registration_proven": False,
        "limitations": "Bounded syntactic ADRP pairing may include clobbered registers; no full dataflow, runtime contents or peer identity proof."
    }
    for address, expected in REGISTRY_REGISTRATION_ANCHORS.items():
        if raw(address-BASE, 4).hex() != expected:
            raise ValueError(f"registry registration instruction mismatch: {address:#x}")
    # Source-backed registration prefix only. IDs assume initial count=0 and
    # adequate capacity. Stop before unexpanded dynamic child registrations.
    # Do not treat object expressions as handler functions or live addresses.
    def pinned_source(address):
        k = f"{address:08x}"
        return (root / f"derived/3.0.3/ghidra12.2/c/{k[4:6]}/{k}.c").read_text(encoding="utf-8")
    registry_prefix = []
    def add_prefix(kind, source, expressions, group):
        start_id = sum(r["registry"] == kind for r in registry_prefix)
        for i, expr in enumerate(expressions):
            registry_prefix.append({"registry": kind, "id_candidate": start_id+i,
                "object_expression": expr, "source_va": f"0x{source:08X}",
                "group": group, "absolute_id_runtime_verified": False,
                "handler_vtable_verified": False})
    def explicit_group(kind, source, first, stride, n, null_count):
        src = pinned_source(source)
        expressions = [f"&DAT_{first+i*stride:08x}" for i in range(n)]
        if any(expr not in src for expr in expressions):
            raise ValueError("registry object group source mismatch")
        if len(re.findall(r'\) = 0;', src)) != null_count:
            raise ValueError("registry group null count mismatch")
        add_prefix(kind, source, expressions+["NULL"]*null_count, "fixed_order_group")
    fixed_source = pinned_source(0x01DD6AB0)
    variable_source = pinned_source(0x01DE7320)
    for needle in ("PTR_DAT_04bc1240", "&DAT_0536d2a8", "iVar6 != 0x6d",
                   "lVar7 + 0x8f8 + (long)iVar6 * 0x28",
                   "FUN_0255f070(&DAT_053814a8)", "FUN_0255f270(&DAT_053814a8)",
                   "FUN_0255f470(&DAT_053814a8)", "FUN_01e2f188"):
        if needle not in fixed_source:
            raise ValueError("fixed registration source mismatch")
    add_prefix("fixed", 0x01DD6AB0, ["PTR_DAT_04bc1240", "&DAT_0536d2a8"], "initial")
    explicit_group("fixed", 0x0255F070, 0x054F57B8, 0x30, 8, 4)
    explicit_group("fixed", 0x0255F270, 0x054F5938, 0x70, 8, 4)
    explicit_group("fixed", 0x0255F470, 0x054F5CB8, 0x18, 8, 4)
    add_prefix("fixed", 0x01DD6AB0,
        [f"*PTR_DAT_04bb4760 + 0x{0x8f8+i*0x28:x}" for i in range(109)],
        "dynamic_object_base_constant_count")
    for needle in ("&DAT_05372580", "**(long **)PTR_DAT_04bb27d0 + 8",
                   "FUN_01d4b980(&DAT_05385868)", "PTR_DAT_04bc14c8", "PTR_DAT_04bc14d0",
                   "FUN_0255ff38(&DAT_05385868)", "FUN_02560138(&DAT_05385868)"):
        if needle not in variable_source:
            raise ValueError("variable registration source mismatch")
    add_prefix("variable", 0x01DE7320, ["&DAT_05372580", "**PTR_DAT_04bb27d0 + 8"], "initial")
    child = pinned_source(0x01D4B980)
    for needle in ("PTR_DAT_04bc12f0", "&DAT_0536d2c0", "&DAT_0536d2f0", "&DAT_0536d320",
                   "lVar3 + 0x30", "lVar3 + 0x60"):
        if needle not in child:
            raise ValueError("initial variable group source mismatch")
    add_prefix("variable", 0x01D4B980, ["PTR_DAT_04bc12f0", "&DAT_0536d2c0", "&DAT_0536d2f0",
        "&DAT_0536d320", "*(*PTR_DAT_04bb27d0 + 0x10)",
        "*(*PTR_DAT_04bb27d0 + 0x10) + 0x30", "*(*PTR_DAT_04bb27d0 + 0x10) + 0x60"], "initial_subgroup")
    add_prefix("variable", 0x01DE7320, ["PTR_DAT_04bc14c8", "PTR_DAT_04bc14d0"], "initial")
    explicit_group("variable", 0x0255FF38, 0x054F6AB8, 0x30, 8, 4)
    explicit_group("variable", 0x02560138, 0x054F6888, 0x38, 10, 0)
    # Source-backed groups only; no runtime IDs after unresolved counts.
    relative_rows = []
    def checked_child(source, expected_rhs):
        stores = re.findall(r'\* 8\) = ([^;\n]+);', pinned_source(source))
        if collections.Counter(stores) != collections.Counter(expected_rhs):
            raise ValueError(f"registry child store set mismatch: {source:#x}")
        return expected_rhs
    def add_relative(kind, source, expressions):
        for i, expr in enumerate(expressions):
            relative_rows.append({"registry": kind, "relative_index": i,
                "object_expression": expr, "source_va": f"0x{source:08X}",
                "absolute_id": None, "handler_vtable_verified": False})
    fixed_offsets = [0x78, 0xa0, 0xc8, 0xf0, 0x118, 0x140, 0x168, 0x190, 0x1b8, 0x1e0]
    checked_child(0x01E2F188, [f"param_1 + {200 if i == 0xc8 else 400 if i == 0x190 else hex(i)}" for i in fixed_offsets])
    add_prefix("fixed", 0x01E2F188, [f"*PTR_DAT_04bb3968 + 0xda0 + {i:#x}" for i in fixed_offsets], "fixed_child_cfg_order")
    variable_objects = [f"&DAT_{0x053d08e8+i*0x30:08x}" for i in range(75)]
    checked_child(0x02068208, variable_objects)
    add_prefix("variable", 0x02068208, variable_objects, "variable_child_linear")
    direct_objects = ["PTR_DAT_04bbc638", "PTR_DAT_04bbbc60", "&DAT_0514e3c8", "&DAT_0514e400",
        "PTR_DAT_04bb6280", "PTR_DAT_04bb6288", "PTR_DAT_04bb6290", "PTR_DAT_04bc2f20",
        "PTR_DAT_04bc2f28", "PTR_DAT_04bc2f30", "&DAT_055642e8", "PTR_DAT_04bc2da8"]
    section = variable_source.split("FUN_02068208(", 1)[1].split("lVar5 = *(long *)PTR_DAT_04bb27f0;", 1)[0]
    if re.findall(r'\* 8\) = ([^;]+);', section) != direct_objects:
        raise ValueError("variable direct group order mismatch")
    add_prefix("variable", 0x01DE7320, direct_objects, "before_optional_pair")
    add_relative("variable", 0x0218818C, checked_child(0x0218818C,
        [f"&DAT_{0x053fbb98+i*0x30:08x}" for i in range(11)]))
    offsets = [0x11f8f0, 0x632c0, 0x63308, 0x2c48, 0x11fa20, 0x120f30, 0x122950, 0x1210c8, 0x121168]
    checked_child(0x02A2D67C, [f"param_1 + {i:#x}" for i in offsets] + ["*(undefined8 *)(param_1 + 0x6c8)"])
    add_relative("variable", 0x02A2D67C, [f"*PTR_DAT_04bb26a8 + {i:#x}" for i in offsets] + ["*(*PTR_DAT_04bb26a8 + 0x6c8)"])
    add_relative("fixed", 0x006F91CC, checked_child(0x006F91CC,
        [f"&DAT_{0x04c898f0+i*0x18:08x}" for i in range(10)]))
    offsets = [0xd8, 0x100, 0x128, 0x150, 0x178, 0x1a0, 0x1c8, 0x1f0]
    checked_child(0x009C2A9C, [f"param_1 + {i:#x}" for i in offsets])
    add_relative("fixed", 0x009C2A9C, [f"*PTR_DAT_04bb47c0 + {i:#x}" for i in offsets])
    owner_rows = []
    for glob, constructor, reset, stride in (
        ("DAT_052c21a0", 0x018DA87C, None, 8),
        ("DAT_051b1b88", 0x013D6CD0, 0x013D8A60, 0x28),
        ("DAT_051b0f08", None, 0x013D6300, 0x18),
        ("DAT_055d9470", None, 0x02971A60, 8),
        ("DAT_055cf3d0", 0x02935420, 0x029377C0, 0x30)):
        if any(f"{glob} + {offset}" not in fixed_source for offset in ("0x18", "0x20")):
            raise ValueError("dynamic owner mismatch")
        if constructor:
            src = pinned_source(constructor)
            if not all(x in src for x in (f"{glob} = puVar3", "*(undefined4 *)(puVar3 + 3) = 0", "puVar3[4] = 0")):
                raise ValueError("owner constructor mismatch")
        if reset:
            if not all(x in pinned_source(reset) for x in ("param_1 + 0x18", "param_1 + 0x20")):
                raise ValueError("owner reset mismatch")
        owner_rows.append({"global": glob, "registration_stride": stride,
            "count_offset": 0x18, "array_offset": 0x20, "constructor_va": hex(constructor) if constructor else None,
            "reset_va": hex(reset) if reset else None, "registration_time_count": None})
    seed_objects = ["DAT_05370a08", "DAT_05370a68", "DAT_05370938", "DAT_04ceac30", "DAT_05370b20", "DAT_051e7870"]
    if any(x not in pinned_source(0x01D75860) for x in seed_objects) or "FUN_01d75860(*(undefined8 *)PTR_DAT_04bc1368,param_2)" not in pinned_source(0x01DBC4E8):
        raise ValueError("extension list seed mismatch")
    # Resolve the exact vptr address written by each constructor, not the
    # secondary allocation/destruction vtable. Slots are relocation evidence;
    # a target in text does not prove the complete callback behavior.
    extension_vtables = []
    for owner, ctor, init, size, vptr, symbol, obj, init_obj in (
        ("DAT_05370a08", 0x01D73FA0, 0x01D73FA0, 0x68, 0x04A5A110, "PTR_LAB", "puVar3", "puVar3"),
        ("DAT_05370a68", 0x01D7462C, 0x01D74708, 0x48d0, 0x04A5A1D8, "PTR_LAB", "pvVar3", "param_1"),
        ("DAT_05370938", 0x01D72444, 0x01D7251C, 0x60, 0x04A5A040, "PTR_LAB", "pvVar3", "param_1"),
        ("DAT_04ceac30", 0x008A2AB8, 0x008A2B90, 0x100, 0x049205B8, "PTR_FUN", "pvVar3", "param_1"),
        ("DAT_05370b20", 0x01D75C4C, 0x01D75C4C, 0x40, 0x04A5A310, "PTR_LAB", "puVar4", "puVar4"),
        ("DAT_051e7870", 0x014B26A4, 0x014B26A4, 0x40, 0x049A6658, "PTR_LAB", "puVar4", "puVar4")):
        ctor_source = pinned_source(ctor)
        if f"{owner} = {obj};" not in ctor_source or f"malloc({size:#x})" not in ctor_source:
            raise ValueError("extension owner constructor mismatch")
        if ctor != init and f"FUN_{init:08x}({obj})" not in ctor_source:
            raise ValueError("extension owner initializer mismatch")
        if f"*{init_obj} = &{symbol}_{vptr:08x};" not in pinned_source(init):
            raise ValueError("extension owner vptr assignment mismatch")
        slot = vptr + 0x10 - BASE
        relocation = rel.get(slot)
        raw_word = struct.unpack("<Q", raw(slot, 8))[0]
        candidate = relative_target(relocation) if relocation is not None else None
        in_text = candidate is not None and start <= candidate < end and candidate % 4 == 0
        extension_vtables.append({"owner": owner, "constructor_va": va(ctor-BASE),
            "initializer_va": va(init-BASE), "object_bytes": size, "vptr_va": va(vptr-BASE),
            "slot_va": va(slot), "raw_word": hex(raw_word), "relocation": relocation,
            "callback_va": va(candidate) if in_text else None, "target_in_text": in_text,
            "callback_window": window(candidate, 0, 0x100) if in_text else [],
            "runtime_verified": False, "complete_callback_behavior_proven": False})
    # Independently downloaded V17 artifact: SHA256 fd6425cbabbb62a872c9ce3ad115ede14221ef4c650219c54d39ca3536c4254b.
    # Exact leaf bodies, including every conditional branch and return.
    # These six C files are absent from the pinned decompiler export; do not
    # require nonexistent source anchors or treat bounded windows as bodies.
    expected_extension = (
        (0x01D74274, "28244029087d40931f01096bea0000542a0440f909600091497928f8280040b908050011280000b9c0035fd6", ["owner+0x18"]),
        (0x01D74470, "c0035fd6", []),
        (0x01D730C4, "28244029087d40931f01096bea000054091040f92a0440f9497928f8280040b908050011280000b9c0035fd6", ["*(owner+0x20)"]),
        (0x008A3684, "282440291f01096bcb0000541f01096bab0100541f01096b6b020054c0035fd6091c40f9087d40932a0440f9497928f82824402908050011280000b91f01096baafeff54093040f92a0440f949d928f82824402908050011280000b91f01096beafdff54093840f92a0440f949d928f8280040b908050011280000b9c0035fd6", ["*(owner+0x38)","*(owner+0x60)","*(owner+0x70)"]),
        (0x01D75E08, "28244029087d40931f01096bea000054090c40f92a0440f9497928f8280040b908050011280000b9c0035fd6", ["*(owner+0x18)"]),
        (0x014B2964, "28244029087d40931f01096bea000054090c40f92a0440f9497928f8280040b908050011280000b9c0035fd6", ["*(owner+0x18)"]),
    )
    extension_append_rows = []
    for row, (target, expected_hex, expressions) in zip(extension_vtables, expected_extension):
        expected = bytes.fromhex(expected_hex)
        if (row["callback_va"] != va(target-BASE) or row["relocation"] is None or
                row["relocation"]["table"] != "RELR" or int(row["raw_word"], 16) != target-BASE or
                raw(target-BASE, len(expected)) != expected):
            raise ValueError("extension callback relocation/body mismatch")
        row["body_bytes_verified"] = len(expected)
        row["capacity_limited_append_max"] = len(expressions)
        row["body_classification"] = "capacity_guarded_append" if expressions else "no_op"
        for index, expression in enumerate(expressions):
            extension_append_rows.append({"owner": row["owner"], "callback_va": row["callback_va"],
                "relative_index": index, "object_expression": expression, "absolute_id": None,
                "requires_free_capacity": True, "runtime_verified": False})
    # Constructor-backed subobjects. The stored internal callback is distinct
    # from the receive virtual method at primary vptr +8.
    handler_rows = []
    descriptor_specs = (
        (0x01D73FA0, 0x04A5A170, False, 0x04A5A190, 0x01D740A8,
         ("puVar3[3] = &PTR_LAB_04a5a170;", "puVar3[5] = &DAT_04a5a190;", "puVar3[7] = &LAB_01d740a8;")),
        (0x01D7251C, 0x04BB5830, True, 0x04A5A0A0, 0x01D72780,
         ("*plVar6 = (long)(PTR_DAT_04bb5830 + 0x10);", "param_1[4] = plVar6;", "&DAT_04a5a0a0;", "&LAB_01d72780;")),
        (0x008A2B90, 0x04920618, False, 0x049206C0, 0x008A2DD0,
         ("param_1[7] = puVar4;", "*puVar4 = &PTR_LAB_04920618;", "&LAB_008a2dd0;")),
        (0x008A2B90, 0x04920618, False, 0x049206C0, 0x008A2FC8,
         ("param_1[0xc] = puVar4;", "*puVar4 = &PTR_LAB_04920618;", "FUN_008a2fc8;")),
        (0x008A2B90, 0x04920618, False, 0x049206C0, 0x008A31D0,
         ("param_1[0xe] = puVar4;", "*puVar4 = &PTR_LAB_04920618;", "&LAB_008a31d0;")),
        (0x01D75C4C, 0x04A5A370, False, 0x04A5A390, 0x01D75DB4,
         ("puVar4[3] = puVar5;", "*puVar5 = &PTR_LAB_04a5a370;", "puVar5[4] = &LAB_01d75db4;")),
        (0x014B26A4, 0x049A66B8, False, 0x049A66D8, 0x014B280C,
         ("puVar4[3] = puVar5;", "*puVar5 = &PTR_LAB_049a66b8;", "puVar5[4] = &LAB_014b280c;")),
    )
    def resolve_slot(address):
        relocation = rel.get(address-BASE)
        target = relative_target(relocation) if relocation is not None else None
        in_text = target is not None and start <= target < end and target % 4 == 0
        return {"slot_va": va(address-BASE), "relocation": relocation,
                "target_va": va(target) if target is not None else None,
                "target_in_text": in_text,
                "instructions": window(target, 0, 0x100) if in_text else []}
    for append, (ctor, symbol, indirect, secondary, callback, needles) in zip(extension_append_rows, descriptor_specs):
        if not all(x in pinned_source(ctor) for x in needles):
            raise ValueError("registered subobject constructor mismatch")
        # PTR_DAT symbol denotes a pointer variable, not the vtable itself.
        ptr_evidence = resolve_slot(symbol) if indirect else None
        vptr = symbol if not indirect else (
            int(ptr_evidence["target_va"], 16) + 0x10 if ptr_evidence["target_va"] is not None else None)
        primary = resolve_slot(vptr + 8) if vptr is not None else None
        handler_rows.append({"owner": append["owner"], "relative_index": append["relative_index"],
            "object_expression": append["object_expression"], "constructor_va": va(ctor-BASE),
            "primary_vptr_source_va": va(symbol-BASE), "primary_vptr_indirect": indirect,
            "primary_vptr_pointer_evidence": ptr_evidence, "primary_vptr_va": va(vptr-BASE) if vptr else None,
            "receive_slot": primary, "secondary_vptr_va": va(secondary-BASE),
            "internal_callback_va": va(callback-BASE),
            "internal_callback_window": window(callback-BASE, 0, 0x100),
            "internal_callback_dispatch_proven": False, "runtime_verified": False})
    receive_source = pinned_source(0x01DB1970)
    staging_source = pinned_source(0x01DAFE10)
    if not all(x in receive_source for x in ("DAT_05385870", "(**(code **)(*plVar10 + 8))")) or not all(
            x in staging_source for x in ("PTR_DAT_04bc14a8", "(**(code **)(*plVar10 + 8))")):
        raise ValueError("receive consumer mismatch")
    fixed_list_consumers = []
    for address, offset, needles in (
        (0x01DD6AB0, 0x18, ("(*plVar11 + 0x18)", "&DAT_053814a8")),
        (0x01DAF8E0, 0x20, ("(*plVar11 + 0x20)", "PTR_DAT_04bc1408")),
        (0x01DBCAF0, 0x40, ("(*plVar4 + 0x40)",))):
        source = pinned_source(address)
        if not all(x in source for x in ("DAT_05370ac0 + 8", "DAT_05370ac0 + 0x14") + needles):
            raise ValueError("fixed extension consumer mismatch")
        fixed_list_consumers.append({"source_va": va(address-BASE), "vtable_offset": offset})
    for address in (0x01D75684, 0x01D7574C):
        if not all(x in pinned_source(address) for x in ("DAT_05370ab8 == param_1", "DAT_05370ac0 = 0;")):
            raise ValueError("fixed extension destruction mismatch")
    fixed_list_relocations = []
    fixed_symbols = {0x05370AB8-BASE, 0x05370AC0-BASE}
    for slot, relocation in sorted(rel.items()):
        target = relative_target(relocation)
        if target in fixed_symbols:
            fixed_list_relocations.append({"slot_va": va(slot), "target_va": va(target), "relocation": relocation})
    fixed_list_evidence = {"consumers": fixed_list_consumers,
        "destruction_functions": ["0x01D75684", "0x01D7574C"],
        "exact_global_relocations": fixed_list_relocations, "constructor_proven": False,
        "members_proven": False}
    payload_source = pinned_source(0x008A2FC8)
    if "param_4 != 0xc" not in payload_source or "FUN_01db1df0" not in payload_source:
        raise ValueError("payload callback source mismatch")
    # V19 artifact independently verified: 3da8c44d0129e8dd4715fb683379cf49ff75ddbab927b7c7e0604b6b39202041.
    # Three unique complete receive wrapper bodies (through their first RET).
    receive_bodies = {
        0x008A4ABC: ("ff8300d1fd7b01a9fd43009128004039a11300d1a8c31f38080c41f8080140f900013fd6fd7b41a9ff830091c0035fd6", None),
        0x01D75E94: ("7f100071e1010054ff8300d1fd7b01a9fd430091480040b9e2230091e80b00b928004039a11300d1a8c31f38080c41f8080140f900013fd6fd7b41a9ff830091c0035fd6", 4),
        0x014B2A04: ("7fc00a71a1030054fd7bbda9fc5701a9fd030091f44f02a9ff030bd1f30300aac8ff9f52e80700f9e0230091f50302aaf40301aa9d2a4b9402568052e0230091e10315aa8a46ad9488024039a11300d1e2230091a8c31f38680e41f8e00313aa080140f900013fd6ff030b91f44f42a9fc5741a9fd7bc3a8c0035fd6", 0x2b0),
    }
    for target, (body, length_guard) in receive_bodies.items():
        if raw(target-BASE, len(bytes.fromhex(body))) != bytes.fromhex(body):
            raise ValueError("receive wrapper body mismatch")
    expected_receivers = [0x008A4ABC]*5 + [0x01D75E94, 0x014B2A04]
    secondary_rows = []
    for descriptor, expected in zip(handler_rows, expected_receivers):
        receive = descriptor["receive_slot"]
        if not receive or receive["target_va"] != va(expected-BASE) or not receive["target_in_text"]:
            raise ValueError("registered receive slot mismatch")
        slot = resolve_slot(int(descriptor["secondary_vptr_va"], 16))
        secondary_rows.append({"owner": descriptor["owner"], "relative_index": descriptor["relative_index"],
            "receive_va": receive["target_va"], "receive_body_bytes": len(bytes.fromhex(receive_bodies[expected][0])),
            "exact_length_guard": receive_bodies[expected][1], "secondary_object_offset": 0x10,
            "secondary_slot": slot, "internal_callback_va": descriptor["internal_callback_va"],
            "internal_callback_dispatch_proven": False, "runtime_verified": False})
    # The variable list global pointer relocation and the fixed list consumer
    # reference the same storage. This is static alias evidence, not a runtime
    # snapshot of list contents.
    expected_globals = {("0x04BC1360", "0x05370AB8"), ("0x04BC1368", "0x05370AC0")}
    if {(x["slot_va"], x["target_va"]) for x in fixed_list_relocations} != expected_globals:
        raise ValueError("extension list global alias relocation mismatch")
    if any(x["relocation"]["table"] != "RELR" for x in fixed_list_relocations):
        raise ValueError("extension list relocation type mismatch")
    fixed_list_evidence["shared_global_storage_proven_static"] = True
    fixed_list_evidence["variable_seed_members_source_confirmed"] = seed_objects
    # Each seed owner's same primary vptr has other lifecycle slots.
    # Extract them without interpreting unresolved/non-executable values.
    shared_slots = []
    for owner in extension_vtables:
        for offset in (0x18, 0x20, 0x40):
            slot = resolve_slot(int(owner["vptr_va"], 16) + offset)
            shared_slots.append({"owner": owner["owner"], "vtable_offset": offset,
                "slot": slot, "complete_callback_behavior_proven": False,
                "runtime_verified": False})
    fixed_list_evidence["shared_seed_slot_candidates"] = shared_slots
    # V20 independently downloaded ZIP, SHA256
    # 33c13c4f307760dcf78ae34f7d559ed904094943391318721e5d4ee879ca8959.
    # Five unique member-pointer adapters have identical complete bodies.
    adapter_bytes = bytes.fromhex("09a040a90a0c40f920058a8b6a000036090040f9286968f8ff8300d1fd7b01a9fd43009129004039a11300d1a9c31f3800013fd6fd7b41a9ff830091c0035fd6")
    adapter_targets = (0x01D742BC, 0x01D731A8, 0x008A4F28, 0x008A4F28, 0x008A4F28, 0x01D75EE0, 0x014B2A88)
    for target in set(adapter_targets):
        if raw(target-BASE, len(adapter_bytes)) != adapter_bytes:
            raise ValueError("secondary adapter byte mismatch")
    adapter_rows = []
    for row, target in zip(secondary_rows, adapter_targets):
        if row["secondary_slot"]["target_va"] != va(target-BASE) or not row["secondary_slot"]["target_in_text"]:
            raise ValueError("secondary adapter target mismatch")
        adapter_rows.append({"owner": row["owner"], "relative_index": row["relative_index"],
            "adapter_va": va(target-BASE), "body_bytes_verified": len(adapter_bytes),
            "context_offset": 8, "member_pointer_offset": 0x10, "adjustment_offset": 0x18,
            "virtual_selector_bit": 0, "internal_callback_va": row["internal_callback_va"],
            "constructor_path_direct_dispatch_supported": True, "runtime_verified": False})
    expected_shared_targets = [
        (0x008A4AB4, 0x008A4AB8, 0x014B29FC),
        (0x008A4AB4, 0x01D74A28, 0x014B29FC),
        (0x008A4AB4, 0x01D730F0, 0x014B29FC),
        (0x008A4AB4, 0x008A4AB8, 0x008A3710),
        (0x008A4AB4, 0x008A4AB8, 0x014B29FC),
        (0x008A4AB4, 0x008A4AB8, 0x014B29FC)]
    expected_flat = [a for group in expected_shared_targets for a in group]
    ret_targets = {0x008A4AB4, 0x008A4AB8, 0x014B29FC}
    for target in ret_targets:
        if raw(target-BASE, 4).hex() != "c0035fd6":
            raise ValueError("shared list no-op mismatch")
    shared_behavior_rows = []
    for row, target in zip(shared_slots, expected_flat):
        if row["slot"]["target_va"] != va(target-BASE) or not row["slot"]["target_in_text"]:
            raise ValueError("shared list slot target mismatch")
        shared_behavior_rows.append({"owner": row["owner"], "vtable_offset": row["vtable_offset"],
            "target_va": va(target-BASE), "classification": "no_op" if target in ret_targets else "nontrivial",
            "runtime_verified": False})
    # Third registry, not Fixed: one complete capacity-guarded append.
    other_single = bytes.fromhex("28244029087d40931f01096bea000054091c40f92a0440f9497928f8280040b908050011280000b9c0035fd6")
    if raw(0x01D730F0-BASE, len(other_single)) != other_single:
        raise ValueError("third registry single append mismatch")
    other_large = window(0x01D74A28-BASE, 0, 0x200)
    other_cleanup = window(0x008A3710-BASE, 0, 0x200)
    fixed_list_evidence["known_seed_fixed_append_max"] = 0
    fixed_list_evidence["shared_behavior_rows"] = shared_behavior_rows
    fixed_list_evidence["other_registry_single_append"] = {"owner": "DAT_05370938",
        "expression": "*(owner+0x38)", "capacity_limited_append_max": 1, "body_bytes_verified": len(other_single)}
    fixed_list_evidence["other_registry_large_window"] = other_large
    fixed_list_evidence["lifecycle_nontrivial_window"] = other_cleanup
    # Third registry: complete 508-byte large-owner registration body.
    third_large_body = bytes.fromhex("282440291f01096b4a0300542a0440f9087d409309202391497928f828244029087d409308050091280000b91f01096b6b0200541f01096b4b0300541f01096b2b0400541f01096b0b0500541f01096beb0500541f01096bcb0600541f01096bab0700541f01096b8b080054c0035fd61f01096bcaffff54400000142a0440f9093a82520900098b497928f82824402908050011280000b91f01096b0afdff542a0440f9095b83520900098b49d928f82824402908050011280000b91f01096b2afcff542a0440f9097c84520900098b49d928f82824402908050011280000b91f01096b4afbff542a0440f9099d85520900098b49d928f82824402908050011280000b91f01096b6afaff542a0440f909be86520900098b49d928f82824402908050011280000b91f01096b8af9ff542a0440f909df87520900098b49d928f82824402908050011280000b91f01096baaf8ff542a0440f9090089520900098b49d928f82824402908050011280000b91f01096bcaf7ff54290440f93fd928f828244029087d409308050091280000b91f01096bcb0000541f01096b6b0100541f01096b4af6ff540f000014290440f93f7928f82824402908050011280000b91f01096beafeff54290440f93fd928f82824402908050011280000b91f01096b6af4ff54290440f93fd928f8280040b908050011280000b9c0035fd6")
    if len(third_large_body) != 508 or raw(0x01D74A28-BASE, 508) != third_large_body:
        raise ValueError("third registry large body mismatch")
    init_third = pinned_source(0x01D7FFB0)
    if "_DAT_05372688 = 0x3000000000;" not in init_third or "DAT_05372690 = &DAT_05372698;" not in init_third:
        raise ValueError("third registry initialization mismatch")
    third_static = pinned_source(0x01D4BAB8)
    third_owner = pinned_source(0x020D85D4)
    static_objects = [0x0536D3B0 + i*0x68 for i in range(16)]
    owner_offsets = [0x13230 + i*0x13298 for i in range(8)]
    import re as third_re
    if set(int(x,16) for x in third_re.findall(r'= &DAT_([0-9a-f]+);', third_static)) != set(static_objects):
        raise ValueError("third static prefix object set mismatch")
    if set(int(x,16) for x in third_re.findall(r'= param_1 \+ 0x([0-9a-f]+);', third_owner)) != set(owner_offsets):
        raise ValueError("third owner prefix object set mismatch")
    if len(third_re.findall(r'\* 8\) = 0;', third_static)) != 4 or len(third_re.findall(r'\* 8\) = 0;', third_owner)) != 4:
        raise ValueError("third prefix null count mismatch")
    third_coord = pinned_source(0x01DAF8E0)
    third_rx = pinned_source(0x01DB1BD0)
    third_copy = pinned_source(0x01D7F8F4)
    if not all(x in third_coord for x in ("FUN_01d4bab8(&DAT_05372688)", "FUN_020d85d4(*(undefined8 *)PTR_DAT_04bb6c70,&DAT_05372688)", "puVar3 = PTR_DAT_04bc1408;", "(*plVar11 + 0x20)", "*(int *)(lVar6 + 0x3c)")):
        raise ValueError("third registry coordinator mismatch")
    if not all(x in third_rx for x in ("puVar8 = PTR_DAT_04bc1408;", "local_6c == 0xc", "(*plVar13 + 0x30)", "FUN_01d7f8f4(", "+ 0x41")):
        raise ValueError("channel two receiver mismatch")
    if not all(x in third_copy for x in ("memcpy(", "(*param_1 + 0x38)", "param_1[4]", "param_1 + 5", "param_1 + 6", "+ 0x2c", "+ 0x41")):
        raise ValueError("channel two accumulation mismatch")
    third_prefix = []
    for group, expressions in (
        ("01D4BAB8", [f"&DAT_{a:08x}" for a in static_objects[:8]] + [None]*4 + [f"&DAT_{a:08x}" for a in static_objects[8:]]),
        ("020D85D4", [f"*PTR_DAT_04bb6c70+{a:#x}" for a in owner_offsets] + [None]*4)):
        for expr in expressions:
            third_prefix.append({"candidate_index": len(third_prefix), "group": group, "object_expression": expr,
                "absolute_id_proven": False, "runtime_verified": False})
    third_extension = []
    layout_rows = []
    large_init = pinned_source(0x01D74708)
    for i in range(8):
        offset = 0x8c8 + i*0x908
        buffer_offset = offset - 0x8a8
        q = offset//8
        if not all(x in large_init for x in (f"param_1[{q:#x}] = &PTR_LAB_04a5a268;",
             f"param_1[{q+4:#x}] = param_1 + {buffer_offset//8:#x};" if i else "param_1[0x11d] = param_1 + 4;",
             f"*(undefined4 *)(param_1 + {q+5:#x}) = 0x8a8;")):
            raise ValueError("third registry object layout mismatch")
        third_extension.append({"group": "01D74A28", "relative_index": i, "object_expression": f"owner+{offset:#x}", "absolute_id": None, "runtime_verified": False})
        layout_rows.append({"relative_index": i, "object_offset": offset, "buffer_offset": buffer_offset,
            "buffer_bytes": 0x8a8, "object_stride": 0x908, "primary_vptr_va": "0x04A5A268"})
    for i in range(8,12):
        third_extension.append({"group": "01D74A28", "relative_index": i, "object_expression": None, "absolute_id": None, "runtime_verified": False})
    third_extension.append({"group": "01D730F0", "relative_index": 0, "object_expression": "*(owner+0x38)", "absolute_id": None, "runtime_verified": False})
    third_evidence = {"initial_capacity": 48, "initial_count": 0, "prefix_rows": third_prefix,
        "extension_rows": third_extension, "known_seed_append_max": len(third_extension),
        "large_body_bytes_verified": len(third_large_body), "large_owner_layout_rows": layout_rows,
        "registry_global_pointer": resolve_slot(0x04BC1408),
        "large_owner_begin_slot": resolve_slot(0x04A5A268+0x30),
        "large_owner_complete_slot": resolve_slot(0x04A5A268+0x38),
        "source_channel_two_link_proven": True, "runtime_registry_count_proven": False}
    # Independently verified V22 artifact:
    # bf03de7de6388477038b7d1e25fee874262155110e01e88e868e40664fd4a89c.
    # Both wrappers delegate through the descriptor's +0x48 object pointer.
    transfer_wrappers = (
        ("begin", 0x01D7FA80, "002440f9800000b4080040f9010140f920001fd6c0035fd6", 0),
        ("complete", 0x01D7FA98, "e80300aa002440f9a00000b4022d40b9080040f9030540f960001fd6c0035fd6", 8),
    )
    global_ptr = third_evidence["registry_global_pointer"]
    if global_ptr["target_va"] != "0x05372688" or global_ptr["relocation"]["table"] != "RELR":
        raise ValueError("third registry global relocation mismatch")
    transfer_business_rows = []
    for phase, target, body, offset in transfer_wrappers:
        wrapper = third_evidence["large_owner_"+phase+"_slot"]
        if (wrapper["target_va"] != va(target-BASE) or wrapper["relocation"]["table"] != "RELR" or
                raw(target-BASE, len(bytes.fromhex(body))) != bytes.fromhex(body)):
            raise ValueError("transfer wrapper mismatch")
        transfer_business_rows.append({"phase": phase, "wrapper_va": va(target-BASE),
            "wrapper_body_bytes_verified": len(bytes.fromhex(body)), "context_pointer_offset": 0x48,
            "length_argument_offset": 0x2c if phase == "complete" else None,
            "business_vptr_va": "0x04A5A238", "business_slot_offset": offset,
            "business_slot": resolve_slot(0x04A5A238+offset), "runtime_verified": False})
    for row in layout_rows:
        index = row["relative_index"]
        descriptor_q = row["object_offset"]//8
        preceding_q = 3 + index*0x121
        lhs = f"param_1[{descriptor_q+9:#x}] = param_1 + {preceding_q:#x};" if index else "param_1[0x122] = param_1 + 3;"
        vptr_assignment = f"param_1[{preceding_q:#x}] = &PTR_LAB_04a5a238;" if index else "param_1[3] = &PTR_LAB_04a5a238;"
        if lhs not in large_init or vptr_assignment not in large_init:
            raise ValueError("transfer context constructor mismatch")
        row["context_pointer_offset"] = 0x48
        row["context_owner_offset"] = preceding_q*8
        row["context_vptr_va"] = "0x04A5A238"
    # Separate ninth seed transfer object. Its primary vptr is indirect.
    # Do not assume its wrapper matches the eight embedded descriptors.
    other_init = pinned_source(0x01D7251C)
    if not all(x in other_init for x in ("param_1[7] = plVar6;", "malloc(0x77d0)", "param_1[6] = __s;",
            "*(undefined4 *)(lVar7 + 0x28) = 0x77d0;", "*(undefined8 *)(lVar7 + 0x20) = uVar2;",
            "*plVar6 = (long)(puVar4 + 0x10);", "puVar4 = PTR_DAT_04bc13f8;",
            "&PTR_LAB_04a5a0c8;", "&LAB_01d72a34;")):
        raise ValueError("other transfer descriptor constructor mismatch")
    other_pointer = resolve_slot(0x04BC13F8)
    other_vptr = int(other_pointer["target_va"], 16)+0x10 if other_pointer["target_va"] else None
    third_evidence["other_seed_transfer_descriptor"] = {
        "owner": "DAT_05370938", "owner_pointer_offset": 0x38, "allocation_bytes": 0x68,
        "buffer_pointer_offset": 0x20, "buffer_bytes": 0x77d0,
        "primary_vptr_pointer": other_pointer, "primary_vptr_va": va(other_vptr-BASE) if other_vptr else None,
        "begin_slot": resolve_slot(other_vptr+0x30) if other_vptr else None,
        "complete_slot": resolve_slot(other_vptr+0x38) if other_vptr else None,
        "internal_callback_candidate": "0x01D72A34", "internal_callback_dispatch_proven": False}
    queue_source = pinned_source(0x01D74E20)
    request_source = pinned_source(0x007F11C4)
    consumer_source = pinned_source(0x007EC1A0)
    if not all(x in queue_source for x in ("param_1 + 0x4858", "uVar17 >> 0xb", "param_1 + 0x4870",
            "param_1 + 0x4874", "param_1 + 0x4878", "case 3:", "case 8:", "case 9:", "case 10:")):
        raise ValueError("transfer identifier queue source mismatch")
    if not all(x in request_source for x in ("DAT_05370a68 + 0x48a8", "FUN_01d74e20(DAT_05370a68,param_3)", "FUN_01db1df0(")):
        raise ValueError("transfer identifier request source mismatch")
    if not all(x in consumer_source for x in ("DAT_05370a68 + 0x48a8", "DAT_05370a68 + 0x18", "* 0x908",
            "lVar11 + 0x8f0", "lVar11 + 0x900", "DAT_05370a68 + 0x4860")):
        raise ValueError("transfer identifier consumer source mismatch")
    third_evidence["transfer_business_rows"] = transfer_business_rows
    third_evidence["transfer_identifier_queue"] = {"source_va": "0x01D74E20",
        "identifier_bits": 16, "classification_shift": 11, "category_to_slot": {"10": 0, "8": 1, "9": 2, "3": 3, "default": 4},
        "identifier_array_offset": 0x4858, "identifier_slots": 5, "queue_storage_pointer_offset": 0x4868,
        "queue_capacity_offset": 0x4870, "queue_head_offset": 0x4874, "queue_count_offset": 0x4878,
        "active_selector_offset": 0x48a8, "request_source": "0x007F11C4", "consumer_source": "0x007EC1A0",
        "identifier_meaning_proven": False, "receive_to_queue_proven": False, "runtime_verified": False}
    # V23 verified artifact SHA256 e50428f6ade76eb1bca3357f1d19a77476072cd298507a8e88597ffb36611387.
    # Complete callback bodies; the LAB exports themselves are unavailable.
    transfer_v24_bodies = (
        (0x1D75188, "08e848b908001279c0035fd6", 12),
        (0x1D75194, "fd7bbda9f65701a9f44f02a9fd030091f67101d013002491d6ba40f908005279c90240791f01096b00020054f50300aae00313aaf40301aaede7a997e97101d0e803002a298543f9a3220091e10314aa200140f9e20313aa6800003650f1a997020000144ef0a997c802407968020079f44f42a9f65741a9fd7bc3a8c0035fd6", 128),
        (0x1D7FC94, "c0035fd6", 4),
        (0x1D7FA4C, "ff8300d1fd7b01a9fd43009128004039a11300d1a8c31f38022c40b9088c44f8080140f900013fd6fd7b41a9ff830091c0035fd6", 52),
    )
    for address, expected_hex, size in transfer_v24_bodies:
        expected = bytes.fromhex(expected_hex)
        if len(expected) != size or raw(address-BASE, size) != expected:
            raise ValueError("transfer V24 callback body mismatch")
    if [r["business_slot"]["target_va"] for r in transfer_business_rows] != ["0x01D75188", "0x01D75194"]:
        raise ValueError("embedded business callback relocation mismatch")
    for address, target in ((0x01D751CC, 0x007EF180), (0x01D751F0, 0x007F1730), (0x01D751F8, 0x007F1330)):
        if direct(struct.unpack("<I", raw(address-BASE, 4))[0], address-BASE) != target-BASE:
            raise ValueError("embedded business direct call mismatch")
    other_descriptor = third_evidence["other_seed_transfer_descriptor"]
    if (other_descriptor["primary_vptr_va"] != "0x04A5A608" or
            other_descriptor["begin_slot"]["target_va"] != "0x01D7FC94" or
            other_descriptor["complete_slot"]["target_va"] != "0x01D7FA4C"):
        raise ValueError("independent transfer callback relocation mismatch")
    other_descriptor["begin_no_op_proven_static"] = True
    other_descriptor["complete_embedded_adapter_offset"] = 0x48
    other_descriptor["complete_length_offset"] = 0x2c
    other_descriptor["complete_adapter_slot"] = resolve_slot(0x04A5A0C8)
    type_source = pinned_source(0x007EF180)
    large_source = pinned_source(0x007F1730)
    small_source = pinned_source(0x007F1330)
    if not all(x in type_source for x in ("uVar8 >> 0xb", "0x11a76d5U", "0x780")):
        raise ValueError("transfer type predicate mismatch")
    if not all(x in large_source for x in ("local_58 = 0x8a8;", "0xa5", "0x800", "FUN_027c1b80(puVar1)", "FUN_007e4920(")):
        raise ValueError("large transfer consumer mismatch")
    if not all(x in small_source for x in ("local_58 = 0x2a8;", "FUN_027c1640(", "FUN_007e4920(")):
        raise ValueError("small transfer consumer mismatch")
    transfer_data_rows = [
        {"predicate_result": False, "consumer_va": "0x007F1330", "data_size_source": 0x2a8,
         "downstream_va": "0x027C1640", "payload_semantics_proven": False, "runtime_verified": False},
        {"predicate_result": True, "consumer_va": "0x007F1730", "data_size_source": 0x8a8,
         "downstream_va": "0x027C1B80", "payload_semantics_proven": False, "runtime_verified": False}]
    third_evidence["embedded_business_dispatch"] = {
        "begin_va": "0x01D75188", "complete_va": "0x01D75194",
        "identifier_source_offset": 0x8e8, "identifier_snapshot_offset": 0x900,
        "classification_function": "0x007EF180", "buffer_context_offset": 8,
        "data_rows": transfer_data_rows, "identifier_reset_proven_static": True,
        "wrapper_body_bytes_verified": sum(n for _, _, n in transfer_v24_bodies),
        "receive_to_pickup_proven": False, "runtime_verified": False}
    # V25: qualify the two embedded transfer payloads as MyDesign formats,
    # based on source fingerprints plus independently published schema.
    # Do not generalize this exclusion to all Channel 2 traffic.
    design_normal = pinned_source(0x027C1640)
    design_pro = pinned_source(0x027C1B80)
    design_resolver = pinned_source(0x007E4920)
    normal_lookup = pinned_source(0x0264E170)
    pro_lookup = pinned_source(0x0264E8E0)
    design_enum = pinned_source(0x00706E58)
    resolved_type = pinned_source(0x007E4BB0)
    for source, needles in (
        (design_normal, ("memcpy(__dest,(void *)((long)param_2 + 0xa5),0x200);", "0x2a5", "0x2a6", "0x2a8", "0xfc", "0xe6546b64", "0x1b873593")),
        (design_pro, ("0xa5", "0x2a5", "0x4a5", "0x6a5", "0x8a8", "0xfc", "0xe6546b64", "0x1b873593")),
        (design_resolver, ("FUN_0264e170(", "FUN_0264e8e0(", "FUN_007ef180(", "== 0x11", "& 0x7f", "lVar5 + 10")),
        (normal_lookup, ("& 0x7f", "99 < uVar14", "== 0", "+ 0x2a8", "0xb60")),
        (pro_lookup, ("& 0x7f", "== 1", "uVar14 < 100", "+ 0x8a8")),
        (design_enum, ("*param_1 = 0x20;", "0x100000000", "0x1f0000001e")),
        (resolved_type, ("== 0x11", "param_1 + 8", "FUN_007ef180("))):
        if not all(x in source for x in needles):
            raise ValueError("MyDesign source fingerprint mismatch")
    # Verify all 32 enum values in the pinned initializer, rather than
    # treating the search result as a nonidentity classification.
    for i in range(16):
        packed = ((2*i+1)<<32) | (2*i)
        if f"= {packed:#x};" not in design_enum:
            raise ValueError("MyDesign enum initializer mismatch")
    design_rows = [
        {"format": "GSaveMyDesignNormal", "size": 0x2a8, "pixel_offset": 0xa5,
         "sheet_count": 1, "sheet_bytes": 0x200, "source_va": "0x027C1640", "lookup_va": "0x0264E170"},
        {"format": "GSaveMyDesignPro", "size": 0x8a8, "pixel_offset": 0xa5,
         "sheet_count": 4, "sheet_bytes": 0x200, "source_va": "0x027C1B80", "lookup_va": "0x0264E8E0"}]
    for row in design_rows:
        row["semantic_evidence"] = "source_layout_plus_external_schema"
        row["pickup_primary_candidate"] = False
        row["runtime_verified"] = False
    third_evidence["my_design_semantic_evidence"] = {
        "rows": design_rows, "classification_confidence": "high_static_crosscheck",
        "schema_reference": "https://github.com/Treeki/CylindricalEarth/blob/master/savefile/save_schema_458758_458753_pseudoC.h",
        "identifier_bits": {"index": [0,6], "subtype": [7,10], "category": [11,15]},
        "enum_values": list(range(32)), "resolver_va": "0x007E4920",
        "hash_field_offset": 0, "hash_algorithm_family": "MurmurHash3_x86_32",
        "hash_seed": 0, "hash_source_bytes": [0x2a8,0x8a8],
        "format_identity_runtime_verified": False,
        "other_channel_two_payloads_excluded": False}
    # V26: descriptor initialization and enqueue-object provenance.
    # Pinned source describes two static descriptor groups; the GOT-like
    # pointer symbols are resolved independently before matching IDs.
    action_init = pinned_source(0x02561080)
    action_descriptor_rows = []
    for first, count, stride, first_id, vptr, aux_vptr, callback, group in (
        (0x054F6AB8, 8, 0x30, 11, 0x04A84608, 0x04A84648, 0x02560374, "per_slot"),
        (0x054F6888, 10, 0x38, 23, 0x04A84628, 0x04A84670, 0x02560674, "subtype")):
        for i in range(count):
            obj = first + i*stride
            aux_name = "PTR_LAB" if group == "per_slot" else "DAT"
            callback_name = "FUN" if group == "per_slot" else "&LAB"
            needles = (f"DAT_{obj:08x} = &PTR_LAB_{vptr:08x};",
                       f"DAT_{obj+8:08x} = 0xffffffff;",
                       f"DAT_{obj+0x10:08x} = &{aux_name}_{aux_vptr:08x};",
                       f"DAT_{obj+0x18:08x} = &DAT_{obj:08x};",
                       f"DAT_{obj+0x20:08x} = {callback_name}_{callback:08x};",
                       f"DAT_{obj+0x28:08x} = 0;")
            if not all(x in action_init for x in needles):
                raise ValueError(f"action descriptor constructor mismatch: {obj:#x}")
            candidates = [r for r in registry_prefix if r["registry"] == "variable" and r["object_expression"] == f"&DAT_{obj:08x}"]
            if len(candidates) != 1 or candidates[0]["id_candidate"] != first_id+i:
                raise ValueError("action descriptor prefix mismatch")
            action_descriptor_rows.append({"group": group, "group_index": i,
                "object_va": va(obj-BASE), "id_field_offset": 8, "initial_id": -1,
                "id_candidate": first_id+i, "stride": stride,
                "vptr_va": va(vptr-BASE), "receive_slot": resolve_slot(vptr+8),
                "aux_vptr_va": va(aux_vptr-BASE), "aux_slot": resolve_slot(aux_vptr),
                "internal_callback_va": va(callback-BASE), "runtime_verified": False})
    snapshot_source = pinned_source(0x025585CC)
    context_source = pinned_source(0x02559330)
    cache_source = pinned_source(0x02558CE0)
    handler_source = pinned_source(0x02560374)
    state_source = pinned_source(0x02559600)
    for src, needles in (
        (snapshot_source, ("PTR_DAT_04bc31c8 + 0xe8", "FUN_01db1df0(", "0x80,0", "local_14 = 4;")),
        (context_source, ("PTR_DAT_04bc31c0", "* 0x30", "*(int *)(puVar1 + 8)", "FUN_01db1df0(", "0x80,0")),
        (cache_source, ("DAT_054f5738 + 0x2e8", "* 0x80", "PTR_DAT_04bc31b0", "PTR_DAT_04bc31b8", "0x58")),
        (handler_source, ("FUN_02559600(param_3)", "net_multiplay_dct_any", "param_3 + 3")),
        (state_source, ("param_1 + 3", "FUN_0251d928(", "PTR_DAT_04bc31b0", "PTR_DAT_04bc31b8", "0x58"))):
        if not all(x in src for x in needles):
            raise ValueError("action message source mismatch")
    action_sender_rows = []
    for source, callsite, symbol, relative_offsets in (
        (0x025585CC, 0x025587F4, 0x04BC31C8, [0xe8]),
        (0x02559330, 0x025595EC, 0x04BC31C0, [8+i*0x30 for i in range(8)])):
        if direct(struct.unpack("<I", raw(callsite-BASE,4))[0],callsite-BASE) != 0x01DB1DF0-BASE:
            raise ValueError("action enqueue callsite mismatch")
        pointer = resolve_slot(symbol)
        for offset in relative_offsets:
            field = int(pointer["target_va"],16)+offset if pointer["target_va"] else None
            matches = [r for r in action_descriptor_rows if field is not None and int(r["object_va"],16)+8 == field]
            action_sender_rows.append({"source_va": va(source-BASE), "callsite_va": va(callsite-BASE),
                "pointer_symbol_va": va(symbol-BASE), "pointer_relocation": pointer["relocation"],
                "pointer_target_va": pointer["target_va"], "id_field_relative_offset": offset,
                "id_field_va": va(field-BASE) if field is not None else None,
                "matched_descriptor_va": matches[0]["object_va"] if len(matches)==1 else None,
                "id_candidate": matches[0]["id_candidate"] if len(matches)==1 else None,
                "payload_size": 0x80, "network_delivery_proven": False, "runtime_verified": False})
    action_message_registration = {"descriptor_rows": action_descriptor_rows, "sender_rows": action_sender_rows,
        "common_handler_source_va": "0x02560374", "state_consumer_va": "0x02559600",
        "subtype_handler_source_missing": True, "snapshot_builder_va": "0x025585CC",
        "snapshot_enqueue_callsite_va": "0x025587F4", "local_cache_writer_va": "0x02558CE0",
        "local_cache_stride": 0x80, "local_cache_owner_offset": 0x2e8,
        "complete_receive_to_pickup_proven": False, "runtime_ids_proven": False}
    # V27: pin V26 address matches and complete receiver/adapter bodies.
    # Independently verified V26 ZIP SHA256
    # adc6c00e3e0ca2bdf497fd9c3f127118960e182dd077eee220b360218dd4a490.
    if [r["id_candidate"] for r in action_sender_rows] != [27]+list(range(11,19)):
        raise ValueError("action sender ID candidate mismatch")
    if [r["pointer_target_va"] for r in action_sender_rows] != ["0x054F6888"]+["0x054F6AB8"]*8:
        raise ValueError("action sender pointer relocation mismatch")
    if any(r["pointer_relocation"]["table"] != "RELR" for r in action_sender_rows):
        raise ValueError("action sender relocation type mismatch")
    action_receiver_body = bytes.fromhex("7f00027141070054ff8302d1fd7b09a9fd430291ff7b0039883201f0e91f8052ff430079087141f908014039ff8b0039ff9300b8ff3b00791f2100710831891ae823003928008052a8831fb8a8835fb81f2d007168010054a8c31fb8a9c35fb82a1d00113f01007149b1891a297d03133f05007168000054a8c31fb8a8c35fb8bfc31fb8a8c35fb8482446a9e8a706a9482447a9e8a707a9482444a9e8a704a9482445a9e8a705a9482442a9e8a702a9482443a9e8a703a9482440a9e8a700a9482441a9e2230091e8a701a928004039a11300d1a8c31f38080c41f8080140f900013fd6fd7b49a9ff830291c0035fd6")
    generic_receiver_body = bytes.fromhex("ff8300d1fd7b01a9fd43009128004039a11300d1a8c31f38080c41f8080140f900013fd6fd7b41a9ff830091c0035fd6")
    for target, body in ((0x02560EC0, action_receiver_body), (0x008A4ABC, generic_receiver_body),
                         (0x02560FB8, adapter_bytes), (0x02561018, adapter_bytes)):
        if raw(target-BASE, len(body)) != body:
            raise ValueError("action receiver body mismatch")
    action_receive_rows = []
    for row in action_descriptor_rows:
        per_slot = row["group"] == "per_slot"
        expected_receive = "0x02560EC0" if per_slot else "0x008A4ABC"
        expected_aux = "0x02560FB8" if per_slot else "0x02561018"
        if row["receive_slot"]["target_va"] != expected_receive or row["aux_slot"]["target_va"] != expected_aux:
            raise ValueError("action receiver relocation mismatch")
        action_receive_rows.append({"id_candidate": row["id_candidate"], "group": row["group"],
            "object_va": row["object_va"], "receive_va": expected_receive, "adapter_va": expected_aux,
            "internal_callback_va": row["internal_callback_va"], "local_exact_length_guard": 128 if per_slot else None,
            "local_stack_copy_bytes": 128 if per_slot else 0, "constructor_direct_dispatch_supported": True,
            "runtime_verified": False})
    # Subtype callback lacks an individual C export. Extract bounded
    # machine-code evidence; no assumption that the entire window belongs
    # to this callback. Keep direct branch candidates separate.
    subtype_window = window(0x02560674-BASE, 0, 0x84c)
    subtype_edges = []
    for ins in subtype_window:
        if ins["mnemonic"] == "bl":
            site = int(ins["va"],16)
            target = direct(struct.unpack("<I",raw(site-BASE,4))[0],site-BASE)
            if target is not None:
                subtype_edges.append({"site_va": va(site-BASE), "target_va": va(target),
                    "within_callback_boundary_proven": False})
    pickup_source = pinned_source(0x0242E2CC)
    action_slot_source = pinned_source(0x02377260)
    general_cache_source = pinned_source(0x0235B0E0)
    refresh_source = pinned_source(0x02559100)
    if not all(x in pickup_source for x in ("FUN_02558ce0(pbVar1,param_4 + 0x18e0,&local_1c0)", "FUN_0231eddc(param_4,0)")):
        raise ValueError("pickup cache caller source mismatch")
    if not all(x in action_slot_source for x in ("lVar14 = param_1 + 0x18e0;", "FUN_0235ad50(param_1,lVar14,1)", "FUN_02559330(param_1 + 0x1ee8,lVar14)", "0x18f3")):
        raise ValueError("actor per-slot sender source mismatch")
    if "FUN_02558ce0(param_1 + 0x1ee8,param_1 + 0x18e0,&local_70)" not in general_cache_source or "FUN_02558ce0(local_84,&local_108,&local_110)" not in refresh_source:
        raise ValueError("general action cache caller source mismatch")
    action_payload_fields = [
        {"offset": 0, "size": 1, "meaning": "player_slot_candidate", "evidence": "02559330/02560374"},
        {"offset": 1, "size": 2, "meaning": "scene_list_index_candidate", "evidence": "02559330 scene lookup then store"},
        {"offset": 3, "size": 2, "meaning": "action_resource_index_candidate", "evidence": "02558ce0/02559330/02559600 call 0251d928"},
        {"offset": 0x13, "size": 1, "meaning": "actor_18f3_counter_candidate", "evidence": "02377260 actor+18f3 vs snapshot+18e0"},
        {"offset": 0x20, "size": 0x58, "meaning": "compared_state_block", "evidence": "02558ce0/02559600"},
        {"offset": 0x78, "size": 2, "meaning": "trailing_state_word_unknown", "evidence": "02558ce0/02558820"}]
    for row in action_payload_fields:
        row["pickup_success_semantics_proven"] = False
    action_message_registration.update({
        "receiver_rows": action_receive_rows,
        "unique_receiver_adapter_bytes_verified": len(action_receiver_body)+len(generic_receiver_body)+2*len(adapter_bytes),
        "subtype_callback_window": subtype_window, "subtype_direct_call_candidates": subtype_edges,
        "subtype_callback_boundary_proven": False, "payload_fields": action_payload_fields,
        "pickup_cache_call_source_confirmed": True, "other_cache_callers_confirmed": 2,
        "actor_per_slot_sender_source_confirmed": True,
        "cache_update_is_unique_pickup_proof": False})
    # V28: the subtype dispatcher contains a genuine ten-entry unsigned
    # halfword jump table. Addresses are static ELF VAs, not runtime hooks.
    # V27 ZIP c657cacaee82e4e082f514ff01450f2ec10104e3e7ce52f5bb47a9c7c9f2098a.
    subtype_dispatch_header = bytes.fromhex("083040b91f250071a8400054ff8303d1fd7b0ba9f56300f9f44f0da9fdc30291c9e000d029812f91ca0000102b7968784a090b8bf30301aaf483009140011fd6")
    if raw(0x02560674-BASE,len(subtype_dispatch_header)) != subtype_dispatch_header:
        raise ValueError("subtype dispatch header mismatch")
    table_va = 0x0417ABE0
    branch_base = 0x025606B4
    table_words = struct.unpack("<10H",raw(table_va-BASE,20))
    branch_targets = [branch_base+4*v for v in table_words]
    expected_branch_set = {0x025606B4,0x02560704,0x025607F4,0x025609C4,0x02560A18,
        0x02560B04,0x02560BA4,0x02560BEC,0x02560C24,0x02560C88}
    if set(branch_targets) != expected_branch_set:
        raise ValueError("subtype jump table target set mismatch")
    subtype_jump_rows = []
    entry_to_direct = {0x025606B4:0x02543394,0x02560704:0x02543510,0x025607F4:0x0254410C,
        0x025609C4:0x02543DDC,0x02560A18:0x02558820,0x02560B04:0x009A6364,0x02560BA4:0x02544858}
    for i,target in enumerate(branch_targets):
        consumer = entry_to_direct.get(target)
        subtype_jump_rows.append({"subtype":i,"id_candidate":23+i,"table_word":table_words[i],
            "branch_entry_va":va(target-BASE),"direct_consumer_candidate":va(consumer-BASE) if consumer else None,
            "runtime_verified":False,"pickup_semantics_proven":False})
    if subtype_jump_rows[4]["branch_entry_va"] != "0x02560A18":
        raise ValueError("snapshot subtype dispatch mismatch")
    lookup_source = pinned_source(0x0251D928)
    header_source = pinned_source(0x0235AD50)
    if not all(x in lookup_source for x in ("DAT_054f5738 + 0x1e0","DAT_054f5738 + 0x1d0","DAT_054f5738 + 0x1d8",
        "DAT_054f5738 + 0xd0","DAT_054f5738 + 0xe8","DAT_054f5738 + 0xf0","&DAT_054f0b60")):
        raise ValueError("action resource lookup mismatch")
    if not all(x in header_source for x in ("param_1 + 0x70","0x280","uVar1 < 0x149","*(undefined2 *)(param_2 + 3) = uVar6;",
        "*(int *)(param_2 + 5)","*(short *)(param_2 + 9)","*(int *)(param_2 + 0xb)",
        "*(undefined2 *)(param_2 + 0xf)","*(short *)(param_2 + 0x11)","param_2[0x15]","param_2[0x16]",
        "param_2[0x18]","999.99994","4.0")):
        raise ValueError("action snapshot header source mismatch")
    for address,needles in (
        (0x02543394,("FUN_023203ac(","param_1 + 0xc")),
        (0x02543510,("FUN_02583354(","0x1198","param_1[0x4c]")),
        (0x0254410C,("FUN_02583354(","0x2b8","param_1[0xe]")),
        (0x02543DDC,("FUN_02816c30(","0x8b8","param_1 + 4")),
        (0x02544858,("0x740","0x424","0x4ec","FUN_01393458("))):
        if not all(x in pinned_source(address) for x in needles):
            raise ValueError("subtype consumer source mismatch")
    action_payload_fields.extend([
        {"offset":5,"size":4,"meaning":"quantized_transform_component_278","evidence":"0235AD50: float*999.99994"},
        {"offset":9,"size":2,"meaning":"quantized_transform_component_27c","evidence":"0235AD50: float*4, int16 saturation"},
        {"offset":0xb,"size":4,"meaning":"quantized_transform_component_280","evidence":"0235AD50: float*999.99994"},
        {"offset":0xf,"size":2,"meaning":"transform_word_2b6","evidence":"0235AD50: copy uint16"},
        {"offset":0x11,"size":2,"meaning":"quantized_023295ec_result","evidence":"0235AD50: float*999.99994, int16 saturation"},
        {"offset":0x15,"size":1,"meaning":"threshold_flag_bit0","evidence":"0235AD50: conditional bit0 update"},
        {"offset":0x16,"size":1,"meaning":"slot_predicate_flag","evidence":"0235AD50: 00a74b78 result <4"},
        {"offset":0x18,"size":1,"meaning":"actor_state_low_nibble","evidence":"0235AD50: actor+1810 low nibble"}])
    for row in action_payload_fields:
        row["pickup_success_semantics_proven"] = False
    action_payload_fields.sort(key=lambda row: row["offset"])
    action_message_registration.update({"subtype_jump_table_va":va(table_va-BASE),
        "subtype_jump_table_rows":subtype_jump_rows,
        "subtype_dispatch_header_bytes_verified":len(subtype_dispatch_header),
        "snapshot_resource_lookup":{"source_va":"0x0251D928","actor_state_source_va":"0x0235AD50",
            "resource_index_offset":3,"resource_index_exclusive_upper_bound":0x149,
            "actor_pointer_offset":0x70,"state_index_offset":0x280,
            "fallback_resource_source":"DAT_054f0b60","resource_name_mapping_proven":False},
        "snapshot_subtype_consumer_source_confirmed":True})
    # V29: independently cross-check the already recovered ELF state registry
    # against the pinned PlayerStateParam export and original BCSV row bytes.
    # No runtime memory access or collection-success inference.
    state_dir = root / "UnPack/1/Bcsv"
    state_csv = state_dir / "PlayerStateParam.csv"
    state_meta = json.loads((state_dir / "PlayerStateParam.json").read_text(encoding="utf-8"))
    state_raw_path = root / "e10617820db06889e1638499478da0de_NCA/1/Bcsv/PlayerStateParam.bcsv"
    state_raw = state_raw_path.read_bytes()
    with state_csv.open(encoding="utf-8-sig", newline="") as f:
        state_params = list(csv.DictReader(f))
    name_col = next(c for c in state_meta["columns"] if c["crc32"] == "2AE273E3")
    assert (state_meta["row_count"],state_meta["row_size"],state_meta["column_count"]) == (329,116,42)
    assert (name_col["offset"],name_col["width_hint"]) == (62,48)
    assert len(state_params) == len(action_rows) == 329
    assert len(state_raw) == 364+329*116
    state_crosscheck_rows = []
    for i,(param,action) in enumerate(zip(state_params,action_rows)):
        offset = 364+i*116
        assert int(param["_row_index"]) == action["id"] == i
        assert int(param["_row_offset_raw"]) == offset
        name_raw = state_raw[offset+62:offset+110].split(b"\x00",1)[0].decode("utf-8")
        assert name_raw == param["hash_2AE273E3"] == action["name"].removeprefix("State::c")
        assert action["name_string_candidates"] and action["callback_address_matches"] == 3
        # Field 16E483F0 appears in the action state consumer; keep its
        # original hash and do not guess its semantic name.
        flag_raw = state_raw[offset+42]
        assert flag_raw == int(param["hash_16E483F0"])
        state_crosscheck_rows.append({"id":i,"id_hex":hex(i),"name":name_raw,
            "bcsv_row_offset":offset,"hash_16E483F0":flag_raw,
            "enter_callback":action["enter_callback"],"update_callback":action["update_callback"],
            "exit_callback":action["exit_callback"],"source_and_elf_name_match":True,
            "runtime_verified":False,"collection_success_proven":False})
    expected_state_names = {34:"PickupWait",35:"Pickup",36:"PickupGetDemo",37:"FtrPickup",
        168:"FencePickup",195:"DoorDecorationPickupReady",196:"DoorDecorationPickupReadyWait",
        197:"DoorDecorationPickupAction",312:"CafeAmiiboPhonePickUp"}
    assert all(state_crosscheck_rows[i]["name"] == name for i,name in expected_state_names.items())
    assert state_crosscheck_rows[35]["exit_callback"] == "0x02393130"
    assert state_crosscheck_rows[36]["update_callback"] == "0x0239324C"
    action_message_registration["state_param_crosscheck"] = {
        "row_count":len(state_crosscheck_rows),"callback_slot_count":len(state_crosscheck_rows)*3,
        "original_bcsv_sha256":sha(state_raw),"csv_sha256":sha(state_csv.read_bytes()),
        "row_size":116,"name_offset":62,"name_width":48,"first_row_offset":364,
        "pickup_named_states":[state_crosscheck_rows[i] for i in expected_state_names],
        "all_names_match":True,"runtime_verified":False,"collection_success_proven":False}
    # V30: phase-specific control-flow and caller-vs-callee success evidence.
    # The call sequence is static evidence, not an executed trace.
    phase_expected = {
        (35,"enter"): (0x02393054, 0x0239307C, 0x0242B478),
        (35,"update"): (0x02393094, 0x023930EC, 0x0242B9E8),
        (35,"exit"): (0x02393130, 0x02393168, 0x0242DD78),
        (36,"enter"): (0x0239320C, 0x02393234, 0x0242DEA0),
        (36,"update"): (0x0239324C, 0x023932A4, 0x0242E2CC),
        (36,"exit"): (0x023932E8, 0x02393320, 0x0242ED14)}
    lifecycle_rows = []
    for (state,phase),(entry,site,target) in phase_expected.items():
        row = next(r for r in pickup_phase_windows if r["id"] == state and r["phase"] == phase)
        assert row["entry_va"] == va(entry-BASE)
        assert any(e["site_va"] == va(site-BASE) and e["target_va"] == va(target-BASE) and e["kind"] == "bl" for e in row["direct_edges"])
        lifecycle_rows.append({"state_id":state,"phase":phase,"callback_va":va(entry-BASE),
            "callsite_va":va(site-BASE),"handler_va":va(target-BASE),
            "runtime_verified":False,"collection_success_proven":False})
    pickup_enter = pinned_source(0x0242B478)
    pickup_update = pinned_source(0x0242B9E8)
    pickup_exit = pinned_source(0x0242DD78)
    demo_enter = pinned_source(0x0242DEA0)
    demo_update = pinned_source(0x0242E2CC)
    demo_exit = pinned_source(0x0242ED14)
    inventory_transaction = pinned_source(0x02673A50)
    for source, needles in (
        (pickup_enter,("param_1 + 0x1900","FUN_016e49e4(&local_94,&local_48,0)")),
        (pickup_update,("FUN_0242d8bc(","FUN_02306630(&local_1b8)","| 0x200;","| 8;","FUN_023164ec(param_4,6)","Player_GetDemo","Get_Pickup")),
        (pickup_exit,("FUN_02306630(&local_30)","| 0x200;","FUN_0242d8bc(")),
        (demo_enter,("0xff800000","0x3fffff","(uVar9 >> 6 & 1) << 0x16")),
        (demo_update,("FUN_0231eddc(param_4,0)","0xffbfffff","FUN_026738b0(pbVar1,&local_1c0,1,0);","FUN_022bbc50(")),
        (demo_exit,("param_1 + 0x178","param_1 + 0x17d2","FUN_026738b0(param_1 + 0x1ee8,&local_18,1,0);")),
        (inventory_transaction,("uVar4 = FUN_027faa50(","if ((uVar4 & 1) != 0)","FUN_02673de0(param_1,local_70,param_2)","FUN_02674420(param_1)","return uVar4 & 1;"))):
        assert all(n in source for n in needles), "pickup lifecycle source mismatch"
    assert demo_update.index("0xffbfffff") < demo_update.index("FUN_026738b0(pbVar1,&local_1c0,1,0);")
    assert inventory_transaction.index("uVar4 = FUN_027faa50(") < inventory_transaction.index("if ((uVar4 & 1) != 0)") < inventory_transaction.index("FUN_02673de0(param_1,local_70,param_2)")
    flag_counts = collections.Counter(row["hash_16E483F0"] for row in state_crosscheck_rows)
    assert flag_counts == {0:328,1:1}
    flag_set_rows = [r["id"] for r in state_crosscheck_rows if r["hash_16E483F0"]]
    assert flag_set_rows == [52] and state_crosscheck_rows[52]["name"] == "ScoopDigGetDemo"
    action_message_registration["pickup_lifecycle_evidence"] = {
        "rows":lifecycle_rows,"pickup_update_and_exit_share_bit9_gate":True,
        "demo_enter_copies_bit6_to_bit22":True,"demo_update_clears_bit22_before_insert":True,
        "demo_exit_tests_bit22":True,"demo_update_exit_ignore_insert_return_source":True,
        "inventory_success_callback_guarded_by_insert_result":True,
        "inventory_transaction_source_va":"0x02673A50","inventory_success_callback_va":"0x02673DE0",
        "flag_16E483F0_distribution":{"0":328,"1":1},"flag_16E483F0_set_state_ids":flag_set_rows,
        "flag_16E483F0_semantics_proven":False,"global_mutual_exclusion_proven":False,
        "runtime_verified":False,"collection_success_proven":False}
    # V31: inventory insertion, stack splitting and slot metadata.
    # The decompiler types param_1 in 027faa50 as short*, so its offsets
    # are in units of two bytes. Normalize against long-based helpers.
    insert_source = pinned_source(0x027FAA50)
    existing_source = pinned_source(0x027FA2DC)
    write_source = pinned_source(0x0277B494)
    recovery_first = pinned_source(0x027FB5C0)
    recovery_second = pinned_source(0x027FB8E0)
    merge_source = pinned_source(0x01AF4104)
    mode_one_source = pinned_source(0x02673DE0)
    ring_source = pinned_source(0x02674F70)
    for source, needles in (
        (insert_source,("FUN_01af0020(", "param_1 + 0xbc", "uVar3 != 1", "uVar3 != 2",
            "uVar8 = 0x1e;", "uVar8 = 0x14;", "uVar10 = 0x28;", "param_1 + 0xac",
            "param_1 + 0x50", "param_1 + 0x5c", "param_1 + 0x52",
            "iVar4 = FUN_01af02d0(", "iVar5 = FUN_01af2610(", "sVar12 == -2",
            "iVar7 = (iVar7 + iVar5) - iVar6;", "if (iVar4 <= iVar7)",
            "FUN_01af4104(", "FUN_027fa2dc(", "iVar4 = iVar4 - iVar7;",
            "FUN_027fb5c0(param_1);", "FUN_027fb8e0(param_1,&local_90);",
            "DAT_0559bc2c", "FUN_0277e788(", "FUN_0277e8b4(", "FUN_0277b494(")),
        (existing_source,("param_1 + 0x158","param_1 + 0xa0","param_1 + 0xb8",
            "param_1 + 0xa4","0x15c) = 0xff;", "FUN_0277b494(")),
        (write_source,("bVar1 = -1 < (int)param_1 && param_1 < param_3;",
            "puVar5 = (undefined2 *)(**(code **)*param_4)(param_4,param_1);",
            "*puVar5 = (short)local_60;", "*(undefined4 *)(puVar5 + 2) = local_5c;",
            "return bVar1;")),
        (merge_source,("FUN_01af28ac(", "uVar2 = iVar4 + iVar3;",
            "FUN_01af2bc0(&local_68,uVar6);", "FUN_01af2bc0(auStack_98,uVar2 - uVar6);",
            "*param_2 = local_90;", "*param_1 = local_60;")),
        (recovery_first,("param_1 + 0x158","param_1 + 0xa0","FUN_0277cb20(")),
        (recovery_second,("param_1 + 0x178","param_1 + 0x158","param_1 + 0xa0")),
        (mode_one_source,("param_2 < 0x28", "lVar9 + 0x158", "lVar9 + 0xa4",
            "0x15c", "*puVar2 = 0xff;", "FUN_02674f70(")),
        (ring_source,('"ItemRingEnable"', "param_2 < 0x28", "*puVar2 = (char)param_3;"))):
        if not all(n in source for n in needles):
            raise ValueError("inventory insertion source fingerprint mismatch")
    assert insert_source.index("FUN_027fb5c0(param_1);") < insert_source.index("FUN_027fb8e0(param_1,&local_90);")
    inventory_layout_rows = [
        {"offset":0,"width":160,"meaning":"array_a_20_items"},
        {"offset":0xa0,"width":4,"meaning":"array_a_count"},
        {"offset":0xa4,"width":20,"meaning":"array_a_slot_metadata"},
        {"offset":0xb8,"width":160,"meaning":"array_b_20_items"},
        {"offset":0x158,"width":4,"meaning":"array_b_count"},
        {"offset":0x15c,"width":20,"meaning":"array_b_slot_metadata"},
        {"offset":0x178,"width":1,"meaning":"capacity_grade"}]
    for row in inventory_layout_rows:
        row["runtime_verified"] = False
    inventory_insert_evidence = {
        "layout_rows":inventory_layout_rows,
        "item_stride":8,"empty_item_id":0xfffe,"capacity_by_grade":{"0":20,"1":30,"2":40},
        "invalid_grade_fallback":0,"max_slots_per_array":20,
        "stack_capacity_scan_source_confirmed":True,
        "preflight_failure_is_terminal":False,
        "merge_remainder_source_confirmed":True,
        "partial_write_before_final_result_possible_static":True,
        "failure_implies_no_mutation":False,
        "full_inventory_recovery_calls":["0x027FB5C0","0x027FB8E0"],
        "recovery_business_semantics_proven":False,
        "output_slot_and_metadata_written_before_final_success_possible":True,
        "mode_one_metadata_clear_value":255,"mode_one_item_ring_condition_source_confirmed":True,
        "slot_writer_source_va":"0x0277B494","runtime_verified":False,
        "collection_success_proven":False}
    action_message_registration["inventory_insert_evidence"] = inventory_insert_evidence
    # V32: separate acquisition bookkeeping from coordinate-based grid removal.
    # These are independently reachable static paths, not a joint transaction.
    for address, needles in (
        (0x02306630, ('"PickUpFirst"', '"PickUpFruitsCount"', '"GetShellDriftCount"', '"HarvestVegetableCount"', '"GatherMushroom"', '"FenceEditCount"', '"MoveFurnitureFieldCount"', '"PE_GetSeasonTraditionItem"')),
        (0x02327084, ("FUN_0369fe54(", "FUN_016e49e4(", "FUN_0264b650(", "FUN_026738b0(", "0xa12", "0x515", "return 1;")),
        (0x02326C70, ("FUN_02327084(", "FUN_026738b0(", "FUN_02648c90(", "FUN_0267b890(", "FUN_0369fe54(", "return uVar6 & 1;")),
        (0x0242D8BC, ("FUN_023273f8(", "FUN_02327084(", "FUN_02326c70(", "param_2 + 0x20", "param_2 + 0x38", "param_2 + 0x37")),
        (0x0369FE54, ("FUN_0277d6c4(", "FUN_01afd600(", "FUN_036a0730(")),
        (0x036A0730, ("local_34 * 0xd0", "FUN_0277d7b4(", "memmove(", "*piVar2 = *piVar2 + 1;")),
        (0x02648C90, ('"HasGottenMarinesuit"', '"HasGottenToolChangeStick"', "FUN_0279ed90(")),
        (0x022C04E0, ("param_1 + 0x16", "param_1 + 0x14", "FUN_022c0670(param_1,&local_38);")),
        (0x022C0670, ("switch(*(undefined1 *)(param_1 + 0x16))", "case 1:", "FUN_01a5033c(&local_d0", "FUN_011f3520(param_2,*(byte *)(param_1 + 0x19) & 7,&local_78);", "param_1 + 0xc", "param_1 + 0xe")),
        (0x011F3520, ("FUN_01a50cb0(param_1,param_2,param_3);", "return uVar8 & 1;")),
        (0x01A50CB0, ("FUN_01a4f798(", "FUN_012e5af4(", "return uVar4 & 1;")),
        (0x012E5AF4, ("!= -2", "== -3", "FUN_0277da10(", "FUN_012e5e20(")),
        (0x012E5E20, ("FUN_012e5518(", "FUN_012e5870(param_1,PTR_DAT_04bb37e0,&local_98);", "PTR_DAT_04bbc188")),
        (0x012E5870, ("*puVar1 = *param_2;", "*(undefined4 *)(puVar1 + 2) = *(undefined4 *)(param_2 + 2);", "uStack_58 = 8;", "param_1 + 0x108"))):
        if not all(n in pinned_source(address) for n in needles):
            raise ValueError(f"acquisition/field source fingerprint mismatch: {address:#x}")
    acquisition_source = pinned_source(0x02326C70)
    assert acquisition_source.index("FUN_02327084(param_1,param_2,param_3);") < acquisition_source.index("FUN_026738b0(param_1,&local_48,1,0);")
    field_source = pinned_source(0x022C0670)
    case_one = field_source[field_source.index("case 1:"):field_source.index("case 2:")]
    assert case_one.index("FUN_01a5033c(") < case_one.index("FUN_011f3520(")
    # Branch 1 can also place a record again; it is not a guaranteed final empty cell.
    assert "FUN_011f3880(" in case_one
    field_path_rows = [
        {"source_va":"0x02306630","role":"pickup_statistics","target_va":None,"returns_receipt":False},
        {"source_va":"0x02327084","role":"special_acquisition","target_va":"0x0369FE54","returns_receipt":False},
        {"source_va":"0x02326C70","role":"conditional_acquisition","target_va":"0x026738B0","returns_receipt":False},
        {"source_va":"0x0369FE54","role":"normalize_item_record","target_va":"0x036A0730","returns_receipt":False},
        {"source_va":"0x022C04E0","role":"scene_dispatch","target_va":"0x022C0670","returns_receipt":False},
        {"source_va":"0x022C0670","role":"type_1_field_remove","target_va":"0x011F3520","returns_receipt":False},
        {"source_va":"0x011F3520","role":"field_remove_wrapper","target_va":"0x01A50CB0","returns_receipt":False},
        {"source_va":"0x01A50CB0","role":"scene_layer_remove","target_va":"0x012E5AF4","returns_receipt":False},
        {"source_va":"0x012E5AF4","role":"coordinate_and_extension_resolve","target_va":"0x012E5E20","returns_receipt":False},
        {"source_va":"0x012E5E20","role":"footprint_remove","target_va":"0x012E5870","returns_receipt":False},
        {"source_va":"0x012E5870","role":"eight_byte_grid_write","target_va":None,"returns_receipt":False}]
    for row in field_path_rows:
        row["runtime_verified"] = False
    action_message_registration["acquisition_field_separation"] = {
        "rows":field_path_rows,"statistics_not_removal":True,
        "special_acquisition_returns_one_without_insert_possible":True,
        "normal_acquisition_returns_one_without_insert_possible":True,
        "exit_item_processing_ignores_acquisition_return":True,
        "item_history_bounded_list_not_grid":True,
        "field_record_type_offset":0x16,"field_remove_type":1,
        "field_record_coordinate_offsets":[0xc,0xe],"field_scene_index_offset":0x14,
        "field_actor_index_offset":0x17,"field_layer_offset":0x19,
        "field_type_one_reads_before_remove":True,"field_type_one_can_replace_after_remove":True,
        "grid_write_bytes":8,"field_remove_wrapper_return_is_receipt":False,
        "joint_order_proven":False,"remote_recipient_inventory_proven":False,
        "runtime_verified":False,"collection_success_proven":False}
    # V33: type-1 construction and action transport candidates.
    for address, needles in (
        (0x022BAF28, ("local_7a = 1;", "local_8c = *param_4;", "local_90 = 0;",
            "local_84 = (undefined2)*(undefined4 *)(param_5 + 8);",
            "local_82 = (undefined2)*(undefined4 *)(param_5 + 0xc);",
            "local_77 = *param_6 & 7;", "uVar6 = (uint)*(byte *)(param_1 + 0x10);",
            "uVar6 = 0xff;", "local_7c = *(undefined2 *)PTR_DAT_04bb6298;",
            "local_79 = (undefined1)uVar6;", "FUN_022ab010(param_1,local_108,&local_90);")),
        (0x022BBADC, ("FUN_01a5033c(auStack_60,&local_58,1,param_3,0);",
            "FUN_022baf28(param_1,param_2,auStack_60,auStack_60,param_3,&local_24);")),
        (0x022BB6DC, ("FUN_022baf28(param_1,param_2,&local_3c,&local_44,&local_58,&local_34);",)),
        (0x022AB010, ("*(undefined8 *)((long)puVar13 + 0xc) = *param_3;",
            "*(undefined4 *)((long)puVar13 + 0x2c) = *(undefined4 *)(param_3 + 4);",
            "FUN_01392f28(param_1,param_2,&local_50);")),
        (0x01392F28, ("local_47 = *(byte *)(param_1 + 0x10);", "FUN_01398524(auStack_a0,local_78);",
            "FUN_01395654(", "0x518")),
        (0x01398524, ("&PTR_LAB_04993e98", "*(byte *)((long)param_1 + 0x17) = bVar2;")),
        (0x01395654, ("FUN_013925c4(PTR_DAT_04bbc638,", "FUN_013925c4(puVar7,",
            "param_1 + 0x2c", "param_2 + 0x17")),
        (0x013925C4, ("FUN_013922f4(", "FUN_01db1df0(", "*(int *)(param_1 + 8)",
            "*param_2 + 0x38", "*param_2 + 0x30"))):
        if not all(n in pinned_source(address) for n in needles):
            raise ValueError(f"field producer source fingerprint mismatch: {address:#x}")
    scene_dispatch_sites = [0x022C5810,0x022C66F0,0x022C8054,0x022C8714,
        0x022C8E24,0x022C8FC8,0x022C90A8,0x022C90DC]
    for site in scene_dispatch_sites:
        assert direct(struct.unpack("<I",raw(site-BASE,4))[0],site-BASE) == 0x022C04E0-BASE
    field_registry_matches = [r for r in registry_prefix if r["registry"] == "variable" and r["object_expression"] == "PTR_DAT_04bbc638"]
    assert len(field_registry_matches) == 1 and field_registry_matches[0]["id_candidate"] == 108
    field_producer_rows = [
        {"offset":0,"size":4,"source_expression":"local_90 = 0","meaning":"initial_key"},
        {"offset":4,"size":8,"source_expression":"*param_4","meaning":"item_record"},
        {"offset":0xc,"size":2,"source_expression":"param_5+8","meaning":"coordinate_a"},
        {"offset":0xe,"size":2,"source_expression":"param_5+c","meaning":"coordinate_b"},
        {"offset":0x14,"size":2,"source_expression":"*PTR_DAT_04bb6298","meaning":"scene_selector"},
        {"offset":0x16,"size":1,"source_expression":"local_7a = 1","meaning":"record_type"},
        {"offset":0x17,"size":1,"source_expression":"param_1+10; clamp >7 to ff","meaning":"player_slot_candidate"},
        {"offset":0x19,"size":1,"source_expression":"*param_6 & 7","meaning":"initial_layer_bits"}]
    for row in field_producer_rows:
        row["runtime_verified"] = False
    action_message_registration["field_producer_evidence"] = {
        "producer_va":"0x022BAF28","field_rows":field_producer_rows,
        "producer_callers":["0x022BBADC","0x022BB6DC"],
        "record_copy_source_va":"0x022AB010","record_copy_size":36,"record_copy_destination_offset":12,
        "scene_dispatch_callsites":[va(s-BASE) for s in scene_dispatch_sites],
        "action_bridge_va":"0x01392F28","action_descriptor_constructor_va":"0x01398524",
        "action_dispatch_va":"0x01395654","send_wrapper_va":"0x013925C4",
        "registry_object_expression":"PTR_DAT_04bbc638","registry_id_candidate":108,
        "registry_pointer_evidence":resolve_slot(0x04BBC638),
        "local_dispatch_alternative_va":"0x013922F4","network_enqueue_va":"0x01DB1DF0",
        "actual_payload_size_proven":False,"same_record_to_receive_proven":False,
        "runtime_message_id_proven":False,"network_delivery_proven":False,
        "network_identity_proven":False,"collection_success_proven":False}
    # V34: registry ID 108 descriptor, distinct from the action payload
    # object passed to the sender. Resolve only source-confirmed pointers.
    for address, needles in (
        (0x01391D70, ("DAT_051a9948 = 0xffffffff;", "DAT_051a9940 = PTR_DAT_04bbc688 + 0x10;",
            "DAT_051a9950 = PTR_DAT_04bbc690 + 0x10;", "DAT_051a9958 = &DAT_051a9940;",
            "DAT_051a9960 = PTR_FUN_04bbc680;", "DAT_051a9968 = 0;")),
        (0x013922F4, ("local_48 = (uint)*param_3;", "uStack_44 = (uint)bVar2;",
            "local_40 = (uint)param_3[2];", "param_3[3] == 1", "param_3[3] == 0",
            "0x518 + 0x78", "lVar6 + 0x58", "lVar6 + 0x68",
            "memcpy(pvVar3,param_3,(ulong)param_4);")),
        (0x01392498, ("FUN_013922f4(", "local_34 = 0xff00;", "FUN_01db1df0(")),
        (0x013925C4, ("local_34 = 0xff01;", "FUN_01db1df0(")),
        (0x0139208C, ("FUN_01392498(PTR_DAT_04bbc638,*(undefined8 *)(param_1 + 0x48));",
            "FUN_01392498(puVar1,*(undefined8 *)(param_1 + 0x28));")),
        (0x0139534C, ("FUN_013925c4(&DAT_051a9940,*(undefined8 *)(param_1 + 0x58));",))):
        if not all(n in pinned_source(address) for n in needles):
            raise ValueError(f"field transport fingerprint mismatch: {address:#x}")
    field_registration = action_message_registration["field_producer_evidence"]
    assert field_registration["registry_pointer_evidence"]["target_va"] == "0x051A9940"
    field_primary_ptr = resolve_slot(0x04BBC688)
    field_secondary_ptr = resolve_slot(0x04BBC690)
    field_callback_ptr = resolve_slot(0x04BBC680)
    assert field_primary_ptr["target_va"] and field_secondary_ptr["target_va"]
    assert field_callback_ptr["target_in_text"]
    field_primary_vptr = int(field_primary_ptr["target_va"],16)+0x10
    field_secondary_vptr = int(field_secondary_ptr["target_va"],16)+0x10
    field_transport_slots = []
    for group,base,offsets in (("registry_primary",field_primary_vptr,(0,8,0x10)),
            ("registry_secondary",field_secondary_vptr,(0,8)),
            ("temporary_action_descriptor",0x04993E98,(0,8,0x10,0x18,0x20,0x28,0x30,0x38))):
        for offset in offsets:
            field_transport_slots.append({"group":group,"vptr_va":va(base-BASE),
                "slot_offset":offset,"slot":resolve_slot(base+offset),"runtime_verified":False})
    assert next(r for r in field_transport_slots if r["group"]=="registry_primary" and r["slot_offset"]==8)["slot"]["target_in_text"]
    assert next(r for r in field_transport_slots if r["group"]=="registry_secondary" and r["slot_offset"]==0)["slot"]["target_in_text"]
    field_registration["descriptor_evidence"] = {
        "object_va":"0x051A9940","initializer_va":"0x01391D70","initial_message_id":-1,
        "primary_vptr_pointer":field_primary_ptr,"secondary_vptr_pointer":field_secondary_ptr,
        "primary_vptr_va":va(field_primary_vptr-BASE),"secondary_vptr_va":va(field_secondary_vptr-BASE),
        "member_callback_pointer":field_callback_ptr,"owner_offset":0x18,"member_pointer_offset":0x20,
        "adjustment_offset":0x28,"initial_adjustment":0,
        "slot_rows":field_transport_slots,"temporary_action_vptr_va":"0x04993E98",
        "temporary_action_is_proven_wire_payload_object":False,
        "local_dispatch_va":"0x013922F4","local_header_index_offsets":[0,1,2],
        "local_header_selector_offset":3,"local_slot_stride":0x518,
        "selector_one_payload_object_offset":0x78,"selector_zero_payload_object_offset":0x58,
        "selector_zero_callback_offset":0x68,"selector_one_callback_proven":False,
        "local_sender_variants":[{"va":"0x01392498","header_word":0xff00},{"va":"0x013925C4","header_word":0xff01}],
        "exact_wire_length_proven":False,"receive_to_local_dispatch_proven":False,
        "runtime_verified":False,"collection_success_proven":False}
    # V35: independently pin the resolved receive chain from V34.
    assert field_primary_vptr == 0x04993C28 and field_secondary_vptr == 0x04993C58
    assert field_callback_ptr["target_va"] == "0x013922F4"
    expected_field_slots = ["0x01DE7290","0x008A4ABC","0x01392434",
        "0x01392968","0x008A4B08","0x01398628","0x0139862C",None,None,
        "0x013ABF6C","0x013AC064","0x013AC0C4","0x013AC0D4"]
    assert [r["slot"]["target_va"] for r in field_transport_slots] == expected_field_slots
    assert raw(0x008A4ABC-BASE,len(generic_receiver_body)) == generic_receiver_body
    assert raw(0x01392968-BASE,len(adapter_bytes)) == adapter_bytes
    for address, needles in (
        (0x01394080, ("*param_1 = &PTR_FUN_04993d10;", "param_1[5] = 0;",
            "param_1[0xb] = 0;", "param_1[0xf] = 0;", "puVar2 = PTR_LAB_04bbc630;",
            "param_1[0xd] = puVar2;", "param_1[0x12] = 0;")),
        (0x01393C20, ("uVar12 * 0x518 + 8", "FUN_01394080(puVar11);",
            "puVar11 = puVar11 + 0xa3;", "lVar10 = lVar10 + -0x518;")),
        (0x01393458, ("0x518 + 0x58", "0x518 + 0x78", "0x518 + 0x2c")),
        (0x01394E84, ("param_1 + 0x78", "param_1 + 0x58", "param_1 + 0x90"))):
        if not all(n in pinned_source(address) for n in needles):
            raise ValueError(f"field slot initialization fingerprint mismatch: {address:#x}")
    field_slot_callback = resolve_slot(0x04BBC630)
    field_action_slot_rows = [
        {"offset":0,"size":8,"initial_value":"0x04993D10","meaning":"primary_vptr"},
        {"offset":0x28,"size":8,"initial_value":"0","meaning":"state_flags_and_status"},
        {"offset":0x58,"size":8,"initial_value":"0","meaning":"selector_zero_message_pointer"},
        {"offset":0x68,"size":8,"initial_value":field_slot_callback["target_va"],"meaning":"selector_zero_callback_candidate"},
        {"offset":0x78,"size":8,"initial_value":"0","meaning":"selector_one_message_pointer"},
        {"offset":0x90,"size":8,"initial_value":"0","meaning":"associated_handler_pointer"}]
    for row in field_action_slot_rows:
        row["runtime_verified"] = False
    transport = field_registration["descriptor_evidence"]
    transport.update({"receive_to_local_dispatch_proven":True,
        "receive_chain_source_static_only":True,"receiver_adapter_bytes_verified":len(generic_receiver_body)+len(adapter_bytes),
        "receiver_chain":["0x008A4ABC","0x01392968","0x013922F4"],
        "action_slot_constructor_va":"0x01394080","action_slot_array_allocator_va":"0x01393C20",
        "action_slot_initialization_rows":field_action_slot_rows,
        "action_slot_callback_pointer":field_slot_callback,
        "actual_message_object_assignment_proven":False,
        "selector_zero_callback_business_semantics_proven":False})
    # V36: pin complete selector-zero callback and recover binding source.
    assert field_slot_callback["target_va"] == "0x01391204"
    field_callback_body = bytes.fromhex("ff0301d1fd7b02a9f44f03a9fd830091c8f00190290840b9e90b00b908b944f9e90b40b90a1140b9080d40f95f01096b0a03805229819f1a2a212a9b290c80b9480940b91f01096b690400544a0940f92bed7cd3281080b94b696bb87f01086ba90300544911098b290540f9490300b40aa3805213252a9b682e40f9c80200b4090140f914004039e00308aa291540f920013fd6000200b40824403909b001d029813491a8c31fb8a8c35fb81f39007108319f1a087d7c93286968f8c80000b4e00b00f9e1230091e00313aaf423003900013fd6f44f43a9fd7b42a9ff030191c0035fd6")
    assert len(field_callback_body) == 228
    assert raw(0x01391204-BASE, len(field_callback_body)) == field_callback_body
    # ADRP+ADD at 013912a0/a4 addresses the 16-byte-stride table.
    # Do not assume the second word is a code pointer or that every
    # unrelocated entry is a null. Record raw values as well.
    field_callback_dispatch_rows = []
    for i in range(14):
        slot = 0x04993D20+i*16
        first,second = struct.unpack("<QQ",raw(slot-BASE,16))
        evidence = resolve_slot(slot)
        field_callback_dispatch_rows.append({"index":i,"slot_va":va(slot-BASE),
            "first_word":hex(first),"second_word":hex(second),
            "target_va":evidence["target_va"],"target_in_text":evidence["target_in_text"],
            "relocation":evidence["relocation"],"runtime_verified":False})
    binding_source = pinned_source(0x01394338)
    binding_specs = [(0x58,0x20,"*(long *)(param_1 + 0x58) = param_2[4];"),
        (0x78,0x28,"*(long *)(param_1 + 0x78) = param_2[5];"),
        (0x90,0x30,"lVar6 = param_2[6];")]
    assert "*(long *)(param_1 + 0x90) = lVar6;" in binding_source
    field_binding_rows = []
    for offset,source_offset,needle in binding_specs:
        assert needle in binding_source
        field_binding_rows.append({"destination_offset":offset,"descriptor_offset":source_offset,
            "binding_function_va":"0x01394338","runtime_verified":False})
    state_binding_names = ["Wait","ColLockWait","ActionWait","ActionHostDelayAction","ActionActiveWait","SequenceEndWait"]
    state_callback_addresses = [(0x01394644,0x01394648,0x0139464c),
        (0x01394650,0x01394654,0x01394830),(0x01394834,0x01394838,0x013948a8),
        (0x013948ac,0x013948b0,0x013949c0),(0x013949c4,0x013949c8,0x01394d4c),
        (0x01394d50,0x01394e04,0x01394e80)]
    assert "FUN_03ebac90(lVar6,6,0,*param_2,0);" in binding_source
    field_state_rows = []
    for i,(name,callbacks) in enumerate(zip(state_binding_names,state_callback_addresses)):
        assert f'"State::c{name}"' in binding_source
        assert all(f"LAB_{address:08x}" in binding_source for address in callbacks)
        field_state_rows.append({"index":i,"name":name,"enter_va":va(callbacks[0]-BASE),
            "update_va":va(callbacks[1]-BASE),"exit_va":va(callbacks[2]-BASE),"runtime_verified":False})
    transport.update({"selector_zero_callback_va":"0x01391204",
        "selector_zero_callback_body_bytes_verified":228,
        "selector_zero_callback_index_offset":9,"selector_zero_callback_index_limit":14,
        "selector_zero_callback_dispatch_table_va":"0x04993D20","selector_zero_callback_dispatch_stride":16,
        "selector_zero_callback_dispatch_rows":field_callback_dispatch_rows,
        "action_slot_binding_source_va":"0x01394338","action_slot_binding_rows":field_binding_rows,
        "action_slot_binding_source_confirmed":True,"action_slot_state_rows":field_state_rows,
        "concrete_message_types_proven":False,"all_non_null_writers_proven":False})
    # V37: independently re-check V36's table and the group-zero
    # allocation/binding sites from ACNH_Resources FactoryAudit artifact
    # 14898142938 (SHA256 72811482baef6a0273ba0f33bb433c49f36f41f49ae63fcc156256dd3aceaf1a).
    expected_callback_targets = [None,"0x01396A60","0x01396D90","0x01396E7C","0x01397228",
        "0x0139724C","0x013972D0","0x013972DC","0x01397380","0x013973A4","0x013973D4",
        "0x0139752C","0x01397538","0x0139755C"]
    assert [r["target_va"] for r in field_callback_dispatch_rows] == expected_callback_targets
    assert all(r["second_word"] == "0x0" for r in field_callback_dispatch_rows)
    assert field_callback_dispatch_rows[0]["first_word"] == "0x0"
    field_callback_target_windows = [resolve_slot(0x04993D20+i*16) for i in range(1,14)]
    # Validate concrete constructor and first binding instruction sequences.
    # These are conditional static group-zero paths, not all runtime types.
    group_zero_signatures = {
        0x013987C4:"01e18052",
        0x013987DC:"ceaf01f0cee13a9109048052090000f92ac101900e8d00f8",
        0x01399698:"dc0900b9",
        0x013996AC:"120a00b9",
        0x013996B8:"eec303a9",
        0x013996DC:"ee2700f9",
        0x01399704:"e16300910cebff97"}
    for site,expected_hex in group_zero_signatures.items():
        expected_bytes = bytes.fromhex(expected_hex)
        assert raw(site-BASE,len(expected_bytes)) == expected_bytes
    # Decode the second constructor's allocation, direct address-point
    # formation and array-head initialization from the previously audited region.
    group_zero_factory_windows = [window(site-BASE,0,0x40) for site in
        (0x013987C0,0x01399104,0x01399410,0x013995D0,0x01399654,0x013996B8)]
    group_zero_handler_head = resolve_slot(0x04BC2EB0)
    assert group_zero_handler_head["target_va"] == "0x04A7EA08"
    group_zero_type_rows = []
    for name,addr,stride,allocation,slot_offset in (
        ("selector_zero",0x04993EB8,0x38,0x708,0x58),
        ("selector_one",0x04993F18,0x30,0x608,0x78),
        ("business_handler",0x04A7EA18,0x10,0x208,0x90)):
        offsets = (0x28,0x30,0x38,0x48) if name != "business_handler" else (0x20,0x28,0x30,0x38,0x40,0x48,0x50,0x58,0x60)
        for offset in offsets:
            group_zero_type_rows.append({"object_role":name,"slot_object_offset":slot_offset,
                "object_stride":stride,"allocation_bytes":allocation,"array_count":32,
                "vptr_va":va(addr-BASE),"virtual_offset":offset,"slot":resolve_slot(addr+offset),
                "runtime_verified":False})
    assert [r["slot"]["target_va"] for r in group_zero_type_rows if r["object_role"]=="business_handler"] == [
        "0x022C6F50","0x022C543C","0x022C7940","0x022C8D48","0x022C9150","0x022C91E8",
        "0x0138D100","0x0138D104","0x022C94B4"]
    # Cross-project report counted 30 allocation and 46 binding BL sites
    # within this initialization region. Re-scan the actual raw text here.
    factory_site_rows = []
    for site in range(0x01398740,0x013AC400,4):
        word = struct.unpack("<I",raw(site-BASE,4))[0]
        if word & 0xFC000000 != 0x94000000:
            continue
        destination = direct(word,site-BASE)
        if destination not in (0x01393C20-BASE,0x01394338-BASE):
            continue
        factory_site_rows.append({"site_va":va(site-BASE),"target_va":va(destination),
            "role":"allocation" if destination==0x01393C20-BASE else "binding",
            "instruction_bytes":raw(site-BASE,4).hex(),"runtime_verified":False})
    assert sum(r["role"]=="allocation" for r in factory_site_rows)==30
    assert sum(r["role"]=="binding" for r in factory_site_rows)==46
    transport.update({"callback_target_windows":field_callback_target_windows,
        "callback_nonnull_target_count":13,
        "callback_companion_words_all_zero":True,
        "group_zero_type_rows":group_zero_type_rows,
        "group_zero_factory_windows":group_zero_factory_windows,
        "factory_direct_call_rows":factory_site_rows,
        "factory_allocation_call_count":30,"factory_binding_call_count":46,
        "factory_callsite_reachability_reverified":False,
        "group_zero_runtime_selection_proven":False,
        "group_zero_exact_wire_length_proven":False})
    # V38: pin the exact six two-instruction accessor bodies from V37.
    # These prove group-zero type-specific lengths, not every ID108 payload.
    field_wire_rows = []
    for role,object_size,wire_size,business_offset,accessors in (
        ("selector_zero",0x38,0x30,0x10,(
            (0x28,0x013AC148,"00400091c0035fd6"),
            (0x30,0x013AC150,"00068052c0035fd6"),
            (0x38,0x013AC158,"00200091c0035fd6"))),
        ("selector_one",0x30,0x28,0xc,(
            (0x28,0x013AC360,"00300091c0035fd6"),
            (0x30,0x013AC368,"00058052c0035fd6"),
            (0x38,0x013AC370,"00200091c0035fd6")))):
        for offset,target,body_hex in accessors:
            row = next(r for r in group_zero_type_rows if r["object_role"]==role and r["virtual_offset"]==offset)
            assert row["slot"]["target_va"] == va(target-BASE)
            assert raw(target-BASE,8) == bytes.fromhex(body_hex)
        assert object_size == wire_size+8
        field_wire_rows.append({"object_role":role,"object_size":object_size,"wire_size":wire_size,
            "wire_pointer_object_offset":8,"business_pointer_object_offset":business_offset,
            "business_pointer_wire_offset":business_offset-8,"business_size":object_size-business_offset,
            "runtime_verified":False})
    class_source = pinned_source(0x01391F64)
    assert all(n in class_source for n in ("*(long **)(param_1 + 0x28)",
        "*(undefined1 *)((long)puVar10 + 0x19) = param_2;",
        "*(byte *)((long)puVar10 + 0x27) = bVar9;",
        "if (7 < bVar9)"))
    dispatch_source = pinned_source(0x01396898)
    assert all(n in dispatch_source for n in ("*(long **)(param_1 + 0x90)",
        "*(long **)(param_1 + 0x58)","local_34 = 2;",
        "if (*(short *)PTR_DAT_04bb6298 != sVar4)","local_34 = 3;",
        "(&DAT_04175390)[(ulong)uVar3 * 2]"))
    # Confirm the five 16-byte dispatch records against original ELF data.
    field_handler_dispatch_rows = []
    for i in range(5):
        site = 0x04175390+i*16
        offset,companion = struct.unpack("<QQ",raw(site-BASE,16))
        assert offset == 0x20+i*8 and companion == 1
        target = resolve_slot(0x04A7EA18+offset)
        field_handler_dispatch_rows.append({"classification":i,"table_va":va(site-BASE),
            "virtual_offset":offset,"companion_word":companion,
            "group_zero_target_va":target["target_va"],"runtime_verified":False})
    # Layout: selector zero business pointer = object+10 = wire+8.
    # Callback reads business+9 = object+19 = wire+11.
    # Selector one producer writes a 36-byte record at object+c = wire+4.
    field_wire_fields = [
        {"selector":-1,"wire_offset":0,"size":3,"meaning":"three_level_action_indices"},
        {"selector":-1,"wire_offset":3,"size":1,"meaning":"message_object_selector"},
        {"selector":0,"wire_offset":0x11,"size":1,"meaning":"business_callback_class"},
        {"selector":0,"wire_offset":0x1f,"size":1,"meaning":"clamped_player_slot_candidate"},
        {"selector":1,"wire_offset":4,"size":36,"meaning":"type_specific_field_record"}]
    for row in field_wire_fields:
        row["runtime_verified"] = False
    transport.update({"group_zero_exact_wire_length_proven":True,
        "group_zero_wire_rows":field_wire_rows,"group_zero_wire_fields":field_wire_fields,
        "group_zero_wire_accessor_bytes_verified":48,
        "field_handler_dispatch_rows":field_handler_dispatch_rows,
        "business_class_writer_va":"0x01391F64","business_handler_dispatch_va":"0x01396898",
        "group_zero_all_message_ids_proven":False,
        "group_zero_full_serialization_schema_proven":False})
    # V39: re-check independently downloaded ACNH_Resources artifact 14899082049
    # switch bytes, and distinguish type-one direct removal from the common mask.
    field_switch_specs = [
        (0x022C543C,0x022C54B0,0x0407A4CC,0x022C54B4,7,27,
         "c50026014d018e04c80163006300ec01f1019e009e008e048e048e048e04900416028e040000000000008e04490259008e0459005900"),
        (0x022C6F50,0x022C6F9C,0x0407A502,0x022C6FA0,8,6,
         "ca00e800a0010000a0010000"),
        (0x022C7940,0x022C7B78,0x0407A50E,0x022C7B7C,1,35,
         "a600ca00e8000e000e000e00bc02bc02bc02bc02bc02bc02bc0200000000000000000301350157018701bc02bc02bc0298009800bc02bc02bc02bc02bc02bc02bc02bc02a301")]
    field_switch_rows = []
    for handler,branch,table_rva,base_va,minimum,count,expected_hex in field_switch_specs:
        data = bytes.fromhex(expected_hex)
        assert len(data)==count*2 and raw(table_rva,len(data))==data
        for i,value in enumerate(struct.unpack("<"+"H"*count,data)):
            target = base_va+value*4
            assert start <= target-BASE < end
            field_switch_rows.append({"handler_va":va(handler-BASE),"branch_va":va(branch-BASE),
                "record_type":minimum+i,"table_va":va(table_rva+i*2),"halfword":value,
                "target_va":va(target-BASE),"runtime_verified":False})
    assert len(field_switch_rows)==68
    assert next(r for r in field_switch_rows if r["handler_va"]=="0x022C7940" and r["record_type"]==1)["target_va"]=="0x022C7E14"
    field_type_one_signatures = {
        0x022C7B54:"885a4039080500511f8900716858005489f500f0293914918a0000102b7968784a090b8b40011fd6",
        0x022C7E14:"88624039a84220374a4701f0815e4039e2a30091881ac079e00316aa891ec0794a0940f9e827062959410091f91700f97c020094484701f008e943f9080140f9080140f908d951391f09007163400054e0a30091951dde97684701f0e0a30091083541f9891ac079a26300d1b9831ef88a1ec07908410091a92b3e29e81700f988664039010940928523de97f3010014",
        0x022C86E8:"885a40391f8d007148010054e803082a290080522821c89a890e80d20901c0f21f0109ea60000054e00314aa73dfff97",
        0x022C8E00:"685a40391f49007181000054e00313aa5cf6ff97685a40391f4d0071e1150054e00313aaafddff97"}
    for site,expected in field_type_one_signatures.items():
        data = bytes.fromhex(expected)
        assert raw(site-BASE,len(data))==data
    for site,target in ((0x022C7E9C,0x01A50CB0),(0x022C8714,0x022C04E0),
                        (0x022C86E0,0x022C2B40),(0x022C8E24,0x022C04E0)):
        assert direct(struct.unpack("<I",raw(site-BASE,4))[0],site-BASE)==target-BASE
    common_mask = 0x800000074
    common_types = [i for i in range(36) if common_mask>>i&1]
    assert common_types == [2,4,5,6,35] and 1 not in common_types
    # 36-byte map record: only name fields supported by source/producer evidence.
    field_record_layout = [
        (0,4,"initial key; multi-type use","producer zero; other consumers read key"),
        (4,8,"item record","source copies eight bytes"),
        (0xc,2,"signed coordinate A","type-one reads signed halfword"),
        (0xe,2,"signed coordinate B","type-one reads signed halfword"),
        (0x10,4,"unknown","not assigned a semantic name"),
        (0x14,2,"scene selector","compared with scene global"),
        (0x16,1,"field operation type","type dispatch"),
        (0x17,1,"player slot candidate","producer context+10; fallback ff"),
        (0x18,1,"type-dependent flags","type-one bit4 gate; other types use high bits"),
        (0x19,1,"layer and other flags","low3 layer; secondary consumer uses bits3..4 and high3"),
        (0x1a,1,"type-dependent flags","secondary consumer uses bits4..6"),
        (0x1b,1,"type-dependent flags","secondary consumer uses bits0/1"),
        (0x1c,1,"type-dependent flags","consumer tests bits0/1 and 5..6"),
        (0x1d,1,"packed coordinate displacement candidate","low/high nibble minus8 in secondary consumer"),
        (0x1e,1,"type-dependent selector","022C8D48 reads for types14..17"),
        (0x1f,1,"type-dependent byte","main consumer reads; semantic name unknown"),
        (0x20,4,"unknown","not assigned a semantic name")]
    field_record_rows = [{"record_offset":o,"wire_offset_group_zero_selector_one":o+4,
        "size":n,"meaning":m,"evidence":e,"runtime_verified":False} for o,n,m,e in field_record_layout]
    assert [b for r in field_record_rows for b in range(r["record_offset"],r["record_offset"]+r["size"])]==list(range(36))
    assert all(n in pinned_source(0x022C0670) for n in ("param_1 + 0x18","param_1 + 0x1a","param_1 + 0x1c","param_1 + 0x1d","param_1 + 0x1f"))
    assert all(n in pinned_source(0x022C2CD0) for n in ("param_1 + 0x1b","param_1 + 0x19) >> 3 & 3","param_1 + 0x19) >> 5"))
    transport.update({"field_switch_rows":field_switch_rows,"field_switch_count":3,
        "field_switch_bytes_verified":136,"type_one_group_zero_branch_va":"0x022C7E14",
        "type_one_direct_remove_callsite":"0x022C7E9C",
        "type_one_direct_remove_target":"0x01A50CB0",
        "type_one_direct_remove_gate_bit4_clear":True,"type_one_direct_remove_session_byte_min":2,
        "common_dispatch_mask":hex(common_mask),"common_dispatch_mask_types":common_types,
        "type_one_common_mask_allows":False,
        "handler_022c8d48_authenticated_switch_proven":False,
        "field_record_layout_rows":field_record_rows,"field_record_layout_bytes":36,
        "field_record_semantics_complete":False,"type_one_runtime_execution_proven":False})
    # V40: distinguish coordinate bookkeeping from session-to-player mapping.
    for address, needles in (
        (0x022C8834, ("DAT_0547b468 = DAT_0547b468 | (byte)(1 << lVar3);",
            "DAT_0547b4b8 = DAT_0547b4b8 | uVar1;",
            "DAT_0547b4b4 = DAT_0547b4b4 & (uVar1 ^ 0xffffffff);",
            "*(undefined4 *)(puVar2 + 1) = *(undefined4 *)(param_3 + 8);",
            "*(undefined4 *)((long)puVar2 + 0xc) = *(undefined4 *)(param_3 + 0xc);",
            "*(undefined1 *)(param_1 + 8) = 1;")),
        (0x022C89E0, ("DAT_0547b468 = DAT_0547b468 & ((byte)(1 << lVar4) ^ 0xff);",
            "uVar3 != 0x20", "param_4 != -1", "iVar2 = *(int *)(param_3 + 8);",
            "iVar1 = *(int *)(param_3 + 0xc);")),
        (0x022C0370, ("DAT_0547b468 = 0;", "_DAT_0547b3f0 = 0xffffffffffffffff;",
            "_DAT_0547b460 = 0xffffffffffffffff;")),
        (0x01A4F4BC, ("&PTR_LAB_049ffa38", "DAT_055c04a0", "0x758f7eaf",
            "FUN_017baf44()", "*(undefined4 *)((long)param_1 + 0xc) = *(undefined4 *)(puVar4 + 7);")),
        (0x02582D8C, ("if (uVar12 < 8)", "lVar10 + 0x476", "DAT_055021a0 + uVar12 * 4",
            "param_2 == 2", "FUN_02582a24(param_1)", "pbVar11 + 0x7c",
            "lVar10 + 0x44c + (ulong)bVar3 * 4", "FUN_0250b360(")),
        (0x0250B360, ("param_1 + 0x13d4", "param_1 + 0x13d6",
            "param_1 + 0x9f64", "param_1 + 0x9f66", "uVar2 = 0xffffffff;")),
        (0x02583354, ("FUN_02582d8c(param_2,param_3)", "param_1 + 0x431fc0",
            "0x46818", "uVar6 * 0x13f0 + 0x13d4", "puVar13[0x4f4]",
            "FUN_026eed64()", "uVar6 * 0x13f0 + 0x13d5")),
        (0x026EED64, ("param_1 + 0x94", "param_1 + 0x90",
            "param_1 + 0xcc", "param_1 + 200", "lVar4 * 8 + 0x60"))):
        if not all(n in pinned_source(address) for n in needles):
            raise ValueError(f"identity/coordinate source fingerprint mismatch: {address:#x}")
    coordinate_append = pinned_source(0x022C8834)
    coordinate_ack = pinned_source(0x022C89E0)
    coordinate_init = pinned_source(0x022C0370)
    coordinate_rows = []
    for i in range(8):
        address = 0x0547B3E8+i*0x10
        x,y = address+8,address+12
        assert f"DAT_{x:08x} == -1" in coordinate_append or f"DAT_{x:08x} != -1" in coordinate_append
        assert f"DAT_{y:08x} == -1" in coordinate_append or f"DAT_{y:08x} != -1" in coordinate_append
        assert f"DAT_{x:08x} == iVar2" in coordinate_ack
        assert f"DAT_{y:08x} == iVar1" in coordinate_ack
        assert f"_DAT_{x:08x} = 0xffffffffffffffff;" in coordinate_init
        coordinate_rows.append({"index":i,"record_va":va(address-BASE),
            "coord_a_va":va(x-BASE),"coord_b_va":va(y-BASE),
            "active_mask_bit":i,"empty_coordinate":-1,"runtime_verified":False})
    identity_mapping_rows = [
        {"stage":"input","owner":"field record","offset":"0x17","meaning":"player_slot_candidate_0_to_7"},
        {"stage":"session_state","owner":"session","offset":"0x476","meaning":"branch_threshold_2"},
        {"stage":"session_mapping","owner":"session","offset":"0x44c+4*slot","meaning":"signed_16bit_eligible_record_ordinal"},
        {"stage":"session_mapping","owner":"session","offset":"0x44e+4*slot","meaning":"session_companion_byte_ff_invalid"},
        {"stage":"session_membership","owner":"session_peer_record","offset":"0x7c","meaning":"membership_bitmask"},
        {"stage":"cache","owner":"DAT_055021A0","offset":"4*slot","meaning":"cached_eligible_record_index"},
        {"stage":"record","owner":"PTR_DAT_04BB4FB8","offset":"0x13f0*index+0x13d4","meaning":"eligibility_flag_a"},
        {"stage":"record","owner":"PTR_DAT_04BB4FB8","offset":"0x13f0*index+0x13d6","meaning":"eligibility_flag_b"},
        {"stage":"record","owner":"PTR_DAT_04BB4FB8","offset":"0x13f0*index+0x13d0","meaning":"object_category_0_to_2"},
        {"stage":"record","owner":"PTR_DAT_04BB4FB8","offset":"0x13f0*index+0x13d5","meaning":"object_slot_candidate"},
        {"stage":"object","owner":"player_object_resolver","offset":"0x90+8*i;0x94+8*i","meaning":"slot_match_and_state_one"}]
    for row in identity_mapping_rows:
        row["runtime_verified"] = False
    transport.update({"coordinate_aux_rows":coordinate_rows,
        "coordinate_aux_append_va":"0x022C8834","coordinate_aux_ack_va":"0x022C89E0",
        "coordinate_aux_init_va":"0x022C0370","coordinate_aux_active_mask_va":"0x0547B468",
        "coordinate_aux_overflow_mask_set_va":"0x0547B4B8","coordinate_aux_overflow_mask_clear_va":"0x0547B4B4",
        "coordinate_ack_clears_active_bit_only":True,"coordinate_ack_is_inventory_receipt":False,
        "scene_context_constructor_va":"0x01A4F4BC",
        "identity_mapping_rows":identity_mapping_rows,"session_to_record_source_confirmed":True,
        "record_to_object_source_confirmed":True,"session_slot_equals_record_index":False,
        "network_id_to_actor_runtime_proven":False,"stable_recipient_identity_proven":False})
    # V41: distinguish the manager's first 32-byte cache from record banks
    # and from 0x740-stride action objects. Sources are pinned, not live traces.
    for address, needles in (
        (0x02581A1C, ("malloc(0x432030)", "FUN_02581b00(pvVar4);", "DAT_055021a0 = pvVar4;")),
        (0x02581B00, ("*param_1 = 0xffffffffffffffff;", "param_1[1] = 0xffffffffffffffff;",
            "param_1[2] = 0xffffffffffffffff;", "param_1[3] = 0xffffffffffffffff;",
            "FUN_024f9b6c(param_1 + 4);", '"TotalEntryPlayer%d"')),
        (0x0250A6B0, ("return 0xffffffff;", "lVar27 = param_1 + lVar28 * 0x13f0;",
            "*(undefined4 *)(lVar27 + 0x13d0) = 3;", "*local_c0 = 0;",
            "*(uint *)(lVar27 + 0x13d0) = param_2;",
            "*local_c0 = *(uint *)(lVar27 + 0x13d0) < 3;",
            "*(undefined1 *)(lVar27 + 0x13d5) = param_3;",
            "*(byte *)(lVar27 + 0x13d6) = param_4 & 1;",
            "*(int *)(lVar27 + 0x13d8) = iVar13;",
            "*(int *)(lVar27 + 0x13dc) = DAT_054ee3f8;",
            "DAT_054ee3f8 = DAT_054ee3f8 + 1;",
            "FUN_02582400();", "*(int *)(param_1 + 0x9f80)")),
        (0x02509B80, ("*puVar5 = (int)lVar4;", "puVar5[0x4f4] = 3;",
            "*(undefined2 *)(puVar5 + 0x4f5) = 0;", "puVar5[0x27e2] = (int)lVar4;",
            "puVar5 = puVar5 + 0x4fc;", "while (lVar4 != 8);")),
        (0x0250A000, ("lVar20 = 0x9f88;", "lVar12 = 8;", "lVar20 = lVar20 + 0x13f0;",
            "lVar10 = lVar10 + 0x13f0;", "while (lVar12 != 0);", "param_1[0x4f4] = 3;")),
        (0x0250B014, ("FUN_0250a6b0(param_1,param_2,param_3,1);",
            "lVar6 = param_1 + 0x9f88 + lVar6 * 0x13f0;",
            "*(undefined4 *)(param_1 + 0x13e4) = *(undefined4 *)(lVar6 + 0x13d8);",
            "*(undefined4 *)(param_1 + 0x13e8) = *(undefined4 *)(lVar6 + 0x13e0);")),
        (0x02582400, ("DAT_055021a0 + 0x20", "0x740", "puVar2[7]",
            "*(uint *)(lVar6 + 0xbc) = (uint)bVar1;"))):
        assert all(n in pinned_source(address) for n in needles), f"player record fingerprint mismatch: {address:#x}"
    player_bank_rows = []
    for i in range(8):
        player_bank_rows.append({"index":i,"primary_offset":i*0x13f0,
            "secondary_offset":0x9f88+i*0x13f0,"record_size":0x13f0,
            "manager_cache_offset":i*4,"manager_action_object_offset":0x20+i*0x740,
            "runtime_verified":False})
    assert 8*0x13f0 == 0x9f80
    player_record_lifecycle_rows = [
        {"offset":0x13d0,"size":4,"initial_value":"3","meaning":"object_category"},
        {"offset":0x13d4,"size":1,"initial_value":"0","meaning":"occupied_flag"},
        {"offset":0x13d5,"size":1,"initial_value":"0","meaning":"object_slot"},
        {"offset":0x13d6,"size":1,"initial_value":"1","meaning":"secondary_eligibility_flag"},
        {"offset":0x13d8,"size":4,"initial_value":"0xffffffff","meaning":"four_value_allocation_candidate"},
        {"offset":0x13dc,"size":4,"initial_value":"0","meaning":"allocation_counter_snapshot"},
        {"offset":0x13e0,"size":4,"initial_value":"0","meaning":"ordering_index_candidate"},
        {"offset":0x13e4,"size":4,"initial_value":"unconfirmed","meaning":"restored_secondary_13d8"},
        {"offset":0x13e8,"size":4,"initial_value":"unconfirmed","meaning":"restored_secondary_13e0"}]
    for row in player_record_lifecycle_rows:
        row["runtime_verified"] = False
    transport.update({"player_bank_rows":player_bank_rows,
        "player_record_lifecycle_rows":player_record_lifecycle_rows,
        "player_manager_allocation_bytes":0x432030,
        "player_manager_constructor_va":"0x02581B00",
        "player_manager_cache_initialization_bytes":32,
        "player_manager_cache_initial_word":0xffffffff,
        "player_record_bank_stride":0x13f0,"player_record_bank_count":2,
        "player_record_secondary_bank_offset":0x9f88,
        "player_record_reset_va":"0x02509B80","player_record_snapshot_reset_va":"0x0250A000",
        "player_record_allocate_va":"0x0250A6B0","player_record_restore_candidate_va":"0x0250B014",
        "player_action_refresh_va":"0x02582400",
        "allocation_counter_is_network_id":False,
        "action_refresh_is_full_mapping_cache_reset_proven":False,
        "all_mapping_cache_writers_proven":False,
        "visitor_join_leave_lifecycle_proven":False})
    # V42: the shared bank rebuild has a concrete sub-player consumer.
    # Do not equate SharePlay with a remote island visitor transition.
    for address, needles in (
        (0x00825CA0, ("FUN_02582fe0(local_74)", "FUN_008134e0(",
            "FUN_0250a000(*(undefined8 *)PTR_DAT_04bb4fb8);",
            "FUN_0250b014(uVar9,0,uVar3);", "FUN_0250b014(uVar9,1,uVar3);",
            '"sys_join_sub_player"', "FUN_00813330(uVar9,uVar11);",
            "param_1 + 0xf8", "param_1 + 0x100")),
        (0x00824BE0, ("FUN_00825ca0(param_1);", '"PE_SharePlay"',
            "FUN_00826090(param_1);", "FUN_02509b80(*(undefined8 *)PTR_DAT_04bb4fb8);")),
        (0x00826090, ("param_1 + 0x158", "FUN_02582fe0(local_24)",
            "param_1 + 0x108", "*(undefined4 *)(param_1 + 0xf8) = 0;",
            "piVar4[1] = piVar4[1] & 0xfffffffe;")),
        (0x008134E0, ("FUN_02582d8c(param_2,1)", "0x13f0", "0x13d5",
            "param_1 + 0x38", "memmove(", "param_1 + 0x48")),
        (0x00813330, ("param_1 + 0x38", "param_1 + 0x3c", "param_1 + 0x48",
            "nn::oe::GetProgramTotalActiveTime()", "FUN_026eec4c(DAT_05574040,param_2)",
            "0x2a710", "0x2a708"))):
        assert all(n in pinned_source(address) for n in needles), f"subplayer lifecycle fingerprint mismatch: {address:#x}"
    rebuild = pinned_source(0x00825CA0)
    assert rebuild.index("FUN_008134e0(") < rebuild.index("FUN_0250a000(") < rebuild.index("FUN_0250b014(uVar9,0,uVar3);")
    assert rebuild.index("FUN_00813330(") < rebuild.index('"sys_join_sub_player"')
    subplayer_lifecycle_rows = [
        {"caller":"0x00824BE0","callee":"0x00825CA0","role":"shareplay_rebuild","scope":"subplayer"},
        {"caller":"0x00825CA0","callee":"0x008134E0","role":"remove_missing_tracking_entry","scope":"subplayer"},
        {"caller":"0x00825CA0","callee":"0x0250A000","role":"snapshot_and_reset_primary","scope":"record_bank"},
        {"caller":"0x00825CA0","callee":"0x0250B014","role":"restore_category_zero_or_one","scope":"record_bank"},
        {"caller":"0x00825CA0","callee":"0x00813330","role":"add_new_tracking_entry","scope":"subplayer"},
        {"caller":"0x00824BE0","callee":"0x00826090","role":"reset_list","scope":"subplayer"},
        {"caller":"0x00824BE0","callee":"0x02509B80","role":"reset_both_record_banks","scope":"record_bank"}]
    for row in subplayer_lifecycle_rows:
        row["runtime_verified"] = False
    transport.update({"subplayer_lifecycle_rows":subplayer_lifecycle_rows,
        "subplayer_rebuild_va":"0x00825CA0","shareplay_update_va":"0x00824BE0",
        "subplayer_join_event_source":"sys_join_sub_player","shareplay_event_source":"PE_SharePlay",
        "snapshot_restore_has_subplayer_consumer":True,
        "allocation_counter_writer_source_va":"0x0250A6B0",
        "allocation_counter_reset_source_proven":False,
        "allocation_counter_all_writers_proven":False,
        "subplayer_lifecycle_is_remote_visitor_proof":False})
    # V43: exclude the tracked qword from identity evidence. The original
    # reader and writer both use nanosecond elapsed time and an accumulated
    # seconds value. This is activity accounting, not a remote identifier.
    for address, needles in (
        (0x00812DC0, ("nn::oe::GetProgramTotalActiveTime()",
            "(lVar5 - *(long *)(piVar6 + 2)) / 1000000000 + *(long *)(piVar6 + 4)",
            "lVar5 + 0x194b0", "lVar4 + 0x2a728", "lVar4 + 0x2a710", "lVar4 + 0x2a708")),
        (0x008122F0, ("nn::oe::GetProgramTotalActiveTime()",
            "*(long *)(*(long *)(lVar8 + 0x2a710) + *plVar9) = (lVar16 - lVar17) / 1000000000 + lVar5;",
            "plVar9 = (long *)(lVar8 + 0x2a708);",
            "lVar8 + 0x2a728", "lVar17 = *(long *)(lVar5 + 8);",
            "lVar5 = *(long *)(lVar14 + 0x10);", '"Player (index:%d)"',
            '"MainPlayer Total (index:%d)"', '"MainPlayer Daily (index:%d)"',
            '"Wherearen Total (index:%d)"', '"Wherearen Daily (index:%d)"',
            "lVar5 + 0x276e78", "lVar5 + 0x276e80", "lVar5 + 0x276e98")),
        (0x00813330, ("*(undefined8 *)(piVar7 + 2) = uVar2;",
            "*(undefined8 *)(piVar7 + 4) =", "lVar4 + 0x2a710", "lVar4 + 0x2a708"))):
        assert all(n in pinned_source(address) for n in needles), f"activity accounting fingerprint mismatch: {address:#x}"
    activity_stat_rows = [
        {"scope":"shared_data","offset":0x276e78,"base_offset":0x276e80,"callback_offset":0x276e98,"label":"unlabeled_elapsed_seconds"},
        {"scope":"player_data","offset":0x2a6d0,"base_offset":0x2a6d8,"callback_offset":0x2a6f0,"label":"MainPlayer Total"},
        {"scope":"player_data","offset":0x2a708,"base_offset":0x2a710,"callback_offset":0x2a728,"label":"Player"},
        {"scope":"player_data","offset":0x2a740,"base_offset":0x2a748,"callback_offset":0x2a760,"label":"MainPlayer Daily"},
        {"scope":"player_data","offset":0x2a778,"base_offset":0x2a780,"callback_offset":0x2a798,"label":"Wherearen Total"},
        {"scope":"player_data","offset":0x2a7b0,"base_offset":0x2a7b8,"callback_offset":0x2a7d0,"label":"Wherearen Daily"}]
    for row in activity_stat_rows:
        row["unit"] = "seconds"
        row["runtime_verified"] = False
        row["identity_evidence"] = False
    transport.update({"activity_stat_rows":activity_stat_rows,
        "activity_seconds_reader_va":"0x00812DC0","activity_seconds_writer_va":"0x008122F0",
        "activity_time_divisor":1000000000,
        "tracked_record_local_index_offset":0,"tracked_record_start_time_offset":8,
        "tracked_record_previous_seconds_offset":16,
        "tracked_qword_is_activity_seconds":True,"tracked_qword_is_network_id":False,
        "stable_recipient_identity_proven":False})
    # V44: distinguish session member rows from the separate peer
    # current/pending record banks used by the network destination grouping.
    for address, needles in (
        (0x02582D8C, ("lVar10 + 0x48", "* 0x80", "pbVar11 + 0x7c",
            "lVar10 + 0x44c + (ulong)bVar3 * 4 + 2",
            "*(int *)(lVar6 + uVar12 * 4) = (int)uVar7;",
            "(*puVar1 & 8) != 0", "(*pbVar11 & 1) != 0")),
        (0x01DB0670, ("*DAT_0537d558 + 0x48", "* 0x20",
            "*DAT_0537d558 + (ulong)bVar3 * 4 + 0x44e",
            "(*puVar2 >> 1 & 1) != 0", "FUN_01cab2e0(")),
        (0x01C94F70, ("param_1 + 0x18", "param_1 + 0x120",
            "plVar1 + ((long)(char)bVar3 & 0xffffffffU) * 4",
            "if (lVar6 == 0)", "(char)plVar2[1] != '\\0'",
            "plVar1[4] == lVar6 && (char)plVar1[5] == '\\0'",
            "param_2 = &DAT_0548e168 + lVar5;")),
        (0x01C94580, ("param_1 + 0x225", "DAT_05ae6a60 + 0x68",
            "param_1 + 0x228", "*(char *)(param_1 + 0x20) == cVar2")),
        (0x01CAB2E0, ("PTR_DAT_04bb21d0 + 0xf88", "lVar11 + 0x225",
            "lVar11 + 0x18 + (ulong)*param_5 * 0x20",
            "PTR_DAT_04bcb7d8 + 0x68", "FUN_01c94f70(lVar11,puVar4 + iVar12,1)",
            "bVar2 != bVar3", "iVar12 != 8", "uVar13 == 0",
            "*puVar8 = uVar13;", "memcpy((void *)puVar8[2],param_3,(ulong)param_4);"))):
        assert all(n in pinned_source(address) for n in needles), f"network grouping fingerprint mismatch: {address:#x}"
    network_member_rows = [{"index":i,"session_member_offset":0x48+i*0x80,
        "session_mapping_offset":0x44c+i*4,"peer_current_offset":0x18+i*0x20,
        "peer_pending_offset":0x120+i*0x20,"runtime_verified":False} for i in range(8)]
    network_group_rows = [
        {"function_va":"0x02582D8C","role":"membership_gate_and_cached_record_index","scope":"session"},
        {"function_va":"0x01DB0670","role":"mapped_peer_flag_bit1_send_gate","scope":"session"},
        {"function_va":"0x01C94F70","role":"same_qword_zero_companion_representative","scope":"peer"},
        {"function_va":"0x01C94580","role":"local_qword_companion_match_and_group_count","scope":"peer"},
        {"function_va":"0x01CAB2E0","role":"destination_mask_grouping_and_local_exclusion","scope":"peer"}]
    for row in network_group_rows:
        row["runtime_verified"] = False
    transport.update({"network_member_rows":network_member_rows,
        "network_group_rows":network_group_rows,
        "session_member_stride":0x80,"session_mapping_stride":4,
        "peer_record_stride":0x20,"peer_current_bank_offset":0x18,"peer_pending_bank_offset":0x120,
        "peer_group_key_size":8,"peer_group_companion_offset":8,
        "peer_group_representative_va":"0x01C94F70","peer_destination_enqueue_va":"0x01CAB2E0",
        "peer_group_mask_static_source_confirmed":True,
        "peer_group_key_is_stable_network_id_proven":False,
        "session_member_constructor_proven":False,"session_mapping_all_writers_proven":False})
    # V45: the root factory does not initialize root+68 to a concrete
    # child, so its vtable cannot substitute for that child's +130 slot.
    # Pin tuple replacement separately from any stable account identity.
    for address, needles in (
        (0x0387E200, ("*param_1 = &PTR_LAB_04b60680;",
            "DAT_05ae6a60 = param_1;", "param_1[0xd] = 0;",
            "malloc(0x2f0)", "malloc(0x30)", "malloc(0x10)", "malloc(0x268)",
            "param_1[3] = puVar4;", "param_1[4] = puVar4;",
            "param_1[2] = puVar4;", "param_1[1] = plVar5;")),
        (0x0389DA58, ("malloc(0x1a0)", "FUN_0387e200(puVar3);",
            "*puVar3 = &PTR_LAB_04b61d08;", "DAT_05ae6ef8 = puVar3;")),
        (0x0388AB80, ("nn::os::LockMutex((MutexType *)(param_1 + 0x43));",
            "lVar18 = *param_2;", "lVar9 = *param_3;", "uVar19 = (uint)*(byte *)(param_2 + 1);",
            "uVar17 = (uint)*(byte *)((long)param_2 + 9);",
            "*(short *)(param_1 + 3) = (short)param_3[1];", "*plVar11 = lVar10;",
            "*(short *)(param_1 + 6) = (short)param_3[1];", "param_1[5] = lVar10;",
            "*(short *)(lVar12 + 0x18) = (short)param_3[1];",
            "*(long *)(lVar12 + 0x10) = lVar14;",
            "*(long *)(lVar12 + 0x10) = lVar9;",
            "FUN_0388d4f0(lVar10);")),
        (0x038847A0, ("(**(code **)(*param_1 + 0x130))(param_1,local_70)",
            "lVar6 + 0x88", "lVar6 + 0x90", "lVar6 + 0x91")),
        (0x01C93BA0, ("(*plVar21 + 0x130)", "lVar15 + 0x88",
            "lVar15 + 0x90", "lVar15 + 0x91"))):
        assert all(n in pinned_source(address) for n in needles), f"network tuple fingerprint mismatch: {address:#x}"
    network_root_rows = [
        {"root_offset":8,"allocation_size":0x268,"constructor":"0389D5E0","initial_value":"allocated"},
        {"root_offset":0x10,"allocation_size":0x10,"constructor":"inline","initial_value":"allocated"},
        {"root_offset":0x18,"allocation_size":0x2f0,"constructor":"038802E0","initial_value":"allocated"},
        {"root_offset":0x20,"allocation_size":0x30,"constructor":"inline","initial_value":"allocated"},
        {"root_offset":0x68,"allocation_size":0,"constructor":"unresolved","initial_value":"null"}]
    tuple_rows = [
        {"scope":"replacement_input","key_offset":0,"companion_a_offset":8,"companion_b_offset":9,"role":"old_or_new_tuple"},
        {"scope":"network_child_local","key_offset":0x10,"companion_a_offset":0x18,"companion_b_offset":0x19,"role":"exact_match_replace"},
        {"scope":"network_child_other","key_offset":0x28,"companion_a_offset":0x30,"companion_b_offset":0x31,"role":"exact_match_replace"},
        {"scope":"network_child_list_entry","key_offset":0x10,"companion_a_offset":0x18,"companion_b_offset":0x19,"role":"exact_match_or_related_key_replace"},
        {"scope":"peer_advertised_data","key_offset":0x88,"companion_a_offset":0x90,"companion_b_offset":0x91,"role":"match_virtual_return_tuple"}]
    for row in network_root_rows+tuple_rows:
        row["runtime_verified"] = False
    transport.update({"network_root_rows":network_root_rows,"network_tuple_rows":tuple_rows,
        "network_root_constructor_va":"0x0387E200","network_root_factory_va":"0x0389DA58",
        "network_root_base_vptr_va":"0x04B60680","network_root_derived_vptr_va":"0x04B61D08",
        "network_root_68_initial_null":True,"network_child_130_target_proven":False,
        "network_tuple_replace_va":"0x0388AB80","network_tuple_consumer_va":"0x038847A0",
        "network_tuple_replace_lock_offset":0x218,"network_tuple_replace_source_confirmed":True,
        "network_group_key_can_be_replaced":True,
        "network_group_key_origin_proven":False,"stable_recipient_identity_proven":False})
    # V46: bounded member-list reconstruction, not a live visitor event.
    for address, needles in (
        (0x0388D4F0, ("nn::os::LockMutex(pMVar1);", "*(undefined4 *)(param_1 + 0x28) = 0;", "*(long *)(lVar16 + 0x10) != 0", "*(char *)(lVar16 + 0x19) == (char)piVar11[-2]", "*puVar19 = uVar20;", "*(int *)(param_1 + 0x1bc) = iVar17;", "*(int *)(param_1 + 0x198) = iVar15;", "*(ulong *)(param_1 + 0x178) = uVar9 & (*(ulong *)(param_1 + 0x180) ^ 0xffffffffffffffff);", "nn::os::UnlockMutex(pMVar1);")),
        (0x0388DBE0, ("*param_2 = 0;", "0x7fffffffffffffff", "lVar6 + 0x540", "lVar6 + 0x548", "lVar4 <= lVar5", "lVar22 < lVar21")),
        (0x0388DE70, ("FUN_03894040", "FUN_038987c0", "FUN_0388e130(param_1,lVar7);", "FUN_0388d4f0(param_1);")),
        (0x0388F4F0, ("param_1 + 0x1a4", "param_1 + 0x1a5", "param_1 + 0x1a6", "FUN_0388d4f0(param_1);", "0x1d8")),
    ):
        assert all(n in pinned_source(address) for n in needles), f"network member rebuild fingerprint mismatch: {address:#x}"
    member_rebuild_rows = [
        {"scope":"source_member_array","offset":"0x08/0x10","meaning":"iterate source pointers; skip zero key","runtime_verified":False},
        {"scope":"nonzero_key_list","offset":"0x28/0x2c/0x30","meaning":"bounded append","runtime_verified":False},
        {"scope":"state_2_list","offset":"0x38/0x3c/0x40","meaning":"bounded append for state 2","runtime_verified":False},
        {"scope":"state_2_nonlocal_list","offset":"0x48/0x4c/0x50","meaning":"exclude exact local tuple","runtime_verified":False},
        {"scope":"group_array","offset":"0x1a8/0x1b0","meaning":"stride 0x30; key and companion_b","runtime_verified":False},
        {"scope":"member_state_masks","offset":"0x178/0x180","meaning":"state 2 and 3 masks; remove state 3 from state 2 mask","runtime_verified":False},
        {"scope":"member_counts","offset":"0x1bc/0x198/0x19c","meaning":"zero companion_a count; state 2 subset; pre-mask popcount","runtime_verified":False},
        {"scope":"ordinal_mapping","offset":"0x158/0x160","meaning":"map member+0x21 to member+0x22, fallback 0xff","runtime_verified":False},
        {"scope":"mapped_member_lists","offset":"0x138/0x148","meaning":"mapped members; exact-local excluded in second list","runtime_verified":False},
        {"scope":"sorted_member_list","offset":"0x48 to 0x68","meaning":"copy and sort via external tuple lookup, not stable identity","runtime_verified":False},
    ]
    transport.update({"network_member_rebuild_va":"0x0388D4F0",
        "network_member_sort_va":"0x0388DBE0","network_member_remove_va":"0x0388DE70",
        "network_member_readiness_va":"0x0388F4F0","network_member_rebuild_source_confirmed":True,
        "network_member_group_companion_b_confirmed":True,"network_member_rebuild_rows":member_rebuild_rows,
        "network_root_68_nonnull_writer_proven":False,"network_live_join_leave_proven":False})
    # V47: internal removal and callback/reset evidence, not airport events.
    for address, needles in (
        (0x0388E130, ("(*plVar1 + 0x1f0)", "local_50 == puVar2[2]", "uStack_48._1_1_", "FUN_038987c0(uVar6,puVar2 + 2,1);", "FUN_038987c0(uVar6,plVar5,1);", "(**(code **)*param_2)(param_2);")),
        (0x03894040, ("param_1 + 0x5a0", "param_1 + 0x568", "param_1 + 0x570", "local_34[0] == 0xff", "param_1 + 0x4d8", "lVar8 + 0x21", "lVar8 + 0x19")),
        (0x038987C0, ("param_1 + 0xb0", "param_1 + 0xb8", "(*plVar2 + 0x78)", "(*plVar2 + 0x80)", "nn::os::LockMutex((MutexType *)(param_1 + 0x80));", "memset((void *)*puVar5,0", "piVar4[4] = 0;", "piVar4[5] = 0;", "param_1 + 0x18")),
        (0x038930B0, ("lVar7 + 0x38", "lVar7 + 0x40", "param_1 + 0x4c8", "param_1 + 0x4b0", "lVar6 + 0x50", "lVar6 + 0x60", "lVar5 + 9")),
    ):
        assert all(n in pinned_source(address) for n in needles), f"network member cleanup fingerprint mismatch: {address:#x}"
    member_cleanup_rows = [
        {"va":"0x0388E130","stage":"child_virtual_1f0","offset":"root+68/vtable+1f0","meaning":"tuple callback before removal","runtime_verified":False},
        {"va":"0x0388E130","stage":"related_member_match","offset":"member+10/18/19","meaning":"zero companion A triggers same key/B nonzero-A cleanup","runtime_verified":False},
        {"va":"0x0388E130","stage":"member_virtual_0","offset":"member vtable+0","meaning":"associated and requested member invocation","runtime_verified":False},
        {"va":"0x03894040","stage":"eligibility_gate","offset":"owner+5a0","meaning":"nonzero gate","runtime_verified":False},
        {"va":"0x03894040","stage":"explicit_tuple_list","offset":"owner+568/570","meaning":"complete tuple match when count nonzero","runtime_verified":False},
        {"va":"0x03894040","stage":"mask_tuple_list","offset":"owner+4d8 or +4b0","meaning":"ordinal bit and complete tuple match","runtime_verified":False},
        {"va":"0x038987C0","stage":"callback_list","offset":"owner+b0/b8","meaning":"select virtual +78 or +80 by argument bit0","runtime_verified":False},
        {"va":"0x038987C0","stage":"buffer_reset","offset":"owner+d0/d8","meaning":"zero per-entry buffers and counters under mutex+80","runtime_verified":False},
        {"va":"0x038987C0","stage":"mask_clear","offset":"owner+18","meaning":"clear selected ordinal bit","runtime_verified":False},
        {"va":"0x038930B0","stage":"ordinal_tuple_validation","offset":"member manager+38/40","meaning":"scan state-2 members and validate indexed full tuple","runtime_verified":False},
    ]
    # Capture relocation evidence separately; do not infer a non-null child binding.
    root_pointer_slot = resolve_slot(0x04BCB7D8)
    transport.update({"network_member_cleanup_rows":member_cleanup_rows,
        "network_member_group_remove_source_confirmed":True,"network_member_eligibility_source_confirmed":True,
        "network_member_callback_reset_source_confirmed":True,"network_member_ordinal_tuple_check_source_confirmed":True,
        "network_root_pointer_slot":root_pointer_slot,"network_child_1f0_target_proven":False,
        "network_cleanup_callback_targets_proven":False,"network_airport_leave_event_proven":False})
    # V48: state transitions and slot swap, without mapping numeric states to airport events.
    for address, needles in (
        (0x0388EE40, ("*(undefined4 *)(lVar11 + 8) = *(undefined4 *)(lVar10 + 8);", "*(undefined4 *)(lVar12 + 8) = 3;", "FUN_0388d4f0();", "+ 0x1b8")),
        (0x0388EAA0, ("*(undefined8 *)(lVar17 + 0x10) = *(undefined8 *)(param_2 + 0x10);", "*(undefined8 *)(param_2 + 0x10) = uVar7;", "*(char *)(param_2 + 0x21) = (char)uVar15;", "FUN_0388d4f0(param_1);", "+ 0x1d8")),
        (0x0388F180, ("FUN_0388d320();", "param_1 + 0x170", "param_1 + 0x1b8", "+ 0x560) = 1;", "FUN_0388d4f0(param_1);", "*(undefined1 *)puVar8 = 0xfe;")),
        (0x03883BA0, ("(*param_1 + 0x260)", "param_3 != 2", "lVar3 + 0x48", "lVar3 + 0x50", "*(undefined4 *)(*plVar4 + 8)")),
    ):
        assert all(n in pinned_source(address) for n in needles), f"network member state fingerprint mismatch: {address:#x}"
    member_state_rows = [
        {"va":"0x0388EE40","stage":"state_inherit","offset":"member+08/+30","meaning":"copy representative state and flag when found","runtime_verified":False},
        {"va":"0x0388EE40","stage":"state_3","offset":"member+08","meaning":"fallback state 3 and rebuild","runtime_verified":False},
        {"va":"0x0388EE40","stage":"state_notify","offset":"child vtable+1b8","meaning":"tuple plus state","runtime_verified":False},
        {"va":"0x0388EAA0","stage":"slot_swap","offset":"member+08..+30","meaning":"swap record payload and bounded text","runtime_verified":False},
        {"va":"0x0388EAA0","stage":"ordinal_rewrite","offset":"member+21","meaning":"rewrite both slot ordinals then rebuild","runtime_verified":False},
        {"va":"0x0388F180","stage":"readiness_prepare","offset":"manager+168/170","meaning":"copy ordinals and fill unused entries with ff","runtime_verified":False},
        {"va":"0x0388F180","stage":"readiness_gate","offset":"manager+1b8 and owner+560","meaning":"set both flags then rebuild","runtime_verified":False},
        {"va":"0x0388F180","stage":"special_entry","offset":"child+a0/a8","meaning":"find or create fe entry; set bit1","runtime_verified":False},
        {"va":"0x03883BA0","stage":"state_fanout","offset":"child vtable+260","meaning":"local full-tuple state2 path fans out list +48/+50","runtime_verified":False},
        {"va":"0x03883BA0","stage":"state_forward","offset":"child vtable+260","meaning":"other tuple/state path forwards one call","runtime_verified":False},
    ]
    transport.update({"network_member_state_rows":member_state_rows,
        "network_member_state_inherit_source_confirmed":True,"network_member_slot_swap_source_confirmed":True,
        "network_member_readiness_begin_source_confirmed":True,"network_member_state_fanout_source_confirmed":True,
        "network_root_refs":network_root_refs,"network_root_store_candidates":network_root_store_candidates,
        "network_root_scan_complete_proven":False,"network_member_state_airport_semantics_proven":False})
    # V49: known publication is thirteen instructions after ADRP; V48 missed it.
    publication = [r for r in network_root_refs if r["adrp_va"] == "0x0387E228"
        and r["site_va"] == "0x0387E25C" and r["address_va"] == "0x05AE6A60" and r["kind"] == "store"]
    assert len(publication) == 1 and publication[0]["distance_instructions"] == 13
    for address, expected in ((0x0387E228,"48130190"),(0x0387E248,"1f7c06a9"),
                              (0x0387E25C,"003105f9"),(0x0389DB0C,"bd81ff97"),
                              (0x0389DB18,"880200f9")):
        assert code[address-BASE-start:address-BASE-start+4].hex() == expected
    assert root_pointer_slot["target_va"] == "0x05AE6A60"
    # The two root vptrs are known, but their table ends and the child vptr are not.
    # Scan a fixed prefix as relocation candidates, not as a recovered class layout.
    root_vtable_rows = []
    root_method_store_rows = []
    for vptr in (0x04B60680,0x04B61D08):
        for offset in range(0,0x100,8):
            slot = resolve_slot(vptr+offset)
            root_vtable_rows.append({"root_vptr":hex(vptr),"slot_offset":hex(offset),
                "slot_va":slot["slot_va"],"target_va":slot["target_va"],
                "target_in_text":slot["target_in_text"],"class_extent_proven":False})
            if not slot["target_in_text"]:
                continue
            target = int(slot["target_va"],16)-BASE
            # Syntactic prefix only: X0 and MOV aliases; branches/calls/clobbers not resolved.
            aliases = {0}
            for pc in range(target,min(target+0x100,end),4):
                word = struct.unpack_from("<I",code,pc-start)[0]
                if word == 0xd65f03c0:
                    break
                if word & 0xffe0ffe0 == 0xaa0003e0 and ((word>>16)&31) in aliases and word&31 != 31:
                    aliases.add(word&31)
                store = scalar_unsigned_store(word)
                if store is not None:
                    imm,size,rn = store
                    if rn in aliases and imm <= 0x68 < imm+size:
                        root_method_store_rows.append({"root_vptr":hex(vptr),"slot_offset":hex(offset),
                            "target_va":slot["target_va"],"site_va":va(pc),"store_kind":"scalar",
                            "base_register":rn,"value_register":word&31,
                            "zero_register_source":word&31==31,"register_provenance_proven":False})
                # STP Xt,Xt2,[Xn,#imm] signed offset (no writeback).
                if word & 0xffc00000 == 0xa9000000 and ((word>>5)&31) in aliases:
                    imm=(word>>15)&127
                    imm=(imm-128 if imm&64 else imm)*8
                    if imm in (0x60,0x68):
                        reg=(word>>10)&31 if imm==0x60 else word&31
                        root_method_store_rows.append({"root_vptr":hex(vptr),"slot_offset":hex(offset),
                            "target_va":slot["target_va"],"site_va":va(pc),"store_kind":"pair",
                            "base_register":(word>>5)&31,"value_register":reg,
                            "zero_register_source":reg==31,"register_provenance_proven":False})
    transport.update({"network_root_publication_instruction_verified":True,
        "network_root_initial_68_pair_clear_verified":True,
        "network_root_pointer_relocation_verified":True,
        "network_root_vtable_prefix_rows":root_vtable_rows,
        "network_root_method_store_candidates":root_method_store_rows,
        "network_root_vtable_extent_proven":False})
    # V50: pin the three actual V49 sites; retain disassembly and candidate definitions.
    # No C export is available for these targets in the pinned source tree.
    expected_root_sites = {
        ("0x0387EE00","0x0387EED8","0xa8",8,False),
        ("0x0387E7E0","0x0387E8A4","0x70",31,True),
        ("0x0387F604","0x0387F6FC","0xc8",31,True)}
    for vptr in (0x04B60680,0x04B61D08):
        actual = {(r["target_va"],r["site_va"],r["slot_offset"],r["value_register"],r["zero_register_source"])
                  for r in root_method_store_rows if r["root_vptr"] == hex(vptr)}
        assert actual == expected_root_sites
    root_lifecycle_rows = []
    root_register_rows = []
    root_callee_rows = []
    detail_cs = Cs(CS_ARCH_ARM64, CS_MODE_ARM)
    detail_cs.detail = True
    for target, site, slot_offset, value_reg, zero_source in sorted(expected_root_sites):
        entry = int(target,16)-BASE
        write_pc = int(site,16)-BASE
        instructions = window(entry,0,write_pc-entry+4)
        assert instructions and instructions[-1]["va"] == site
        if value_reg == 8:
            assert instructions[-1]["mnemonic"] == "str"
            assert instructions[-1]["operands_rva"] == "x8, [x20, #0x68]"
        else:
            assert instructions[-1]["mnemonic"] == "stp"
        root_lifecycle_rows.append({"entry_va":target,"site_va":site,"slot_offset":slot_offset,
            "value_register":value_reg,"zero_register_source":zero_source,
            "instruction_bytes":instructions[-1]["bytes"],"instruction_operands":instructions[-1]["operands_rva"],
            "linear_prefix":instructions,"direct_inbound":inbound[entry],
            "register_provenance_proven":False,"runtime_verified":False})
        for ins in detail_cs.disasm(code[entry-start:write_pc-start+4],entry):
            reads,writes=ins.regs_access()
            written={ins.reg_name(r) for r in writes}
            tracked=sorted(written & {"x0","w0","x8","w8","x20","w20"})
            # Calls and branch barriers are listed even without explicit tracked registers.
            barrier=ins.mnemonic in ("bl","blr","br","ret","b") or ins.mnemonic.startswith(("b.","cb","tb"))
            if tracked or barrier:
                root_register_rows.append({"entry_va":target,"site_va":va(ins.address),
                    "mnemonic":ins.mnemonic,"operands_rva":ins.op_str,"bytes":bytes(ins.bytes).hex(),
                    "tracked_register_writes":",".join(tracked),"control_flow_barrier":barrier,
                    "register_provenance_proven":False})
            dest=direct(int.from_bytes(bytes(ins.bytes),"little"),ins.address)
            if dest is not None and start <= dest < end and dest % 4 == 0:
                root_callee_rows.append({"entry_va":target,"site_va":va(ins.address),
                    "target_va":va(dest),"kind":ins.mnemonic,
                    "callee_prefix":window(dest,0,0x180),"function_boundary_proven":False})
    transport.update({"network_root_lifecycle_sites":root_lifecycle_rows,
        "network_root_register_definition_candidates":root_register_rows,
        "network_root_lifecycle_direct_callee_candidates":root_callee_rows,
        "network_root_bind_candidate_instruction_verified":True,
        "network_root_bind_value_proven_nonnull":False,
        "network_root_bind_value_proven_constructor":False})
    # V51: the V50 artifact disproves the X20=this assumption for all three sites.
    # Keep historical candidates, separately record exact allocation and publication anchors.
    root_factory_rows = []
    for entry,save,alloc,local_store,publish,root_offset,size,end_va,anchors in (
        (0x0387E7E0,0x0387E7F8,0x0387E854,0x0387E8A4,0x0387E980,0x30,0x118,0x0387E994,
         ((0x0387E838,"01238052"),(0x0387E850,"1c242b97"),(0x0387E854,"f40300aa"),(0x0387E85C,"f4031faa"),(0x0387E8A4,"9ffe06a9"),(0x0387E980,"741a00f9"))),
        (0x0387EE00,0x0387EE10,0x0387EE6C,0x0387EED8,0x0387EEF8,0x60,0xD8,0x0387EF08,
         ((0x0387EE50,"011b8052"),(0x0387EE68,"96222b97"),(0x0387EE6C,"f40300aa"),(0x0387EE74,"f4031faa"),(0x0387EEC4,"28a100b1"),(0x0387EED8,"883600f9"),(0x0387EEF8,"743200f9"))),
        (0x0387F604,0x0387F628,0x0387F67C,0x0387F6FC,0x0387F854,0x80,0x238,0x0387F864,
         ((0x0387F660,"01478052"),(0x0387F678,"92202b97"),(0x0387F67C,"f40300aa"),(0x0387F684,"f4031faa"),(0x0387F6FC,"9f7e06a9"),(0x0387F854,"744200f9")))):
        for address,expected in ((save,"f30300aa"),)+anchors:
            assert code[address-BASE-start:address-BASE-start+4].hex() == expected
        root_factory_rows.append({"entry_va":va(entry-BASE),"root_save_va":va(save-BASE),
            "allocation_result_va":va(alloc-BASE),"local_store_va":va(local_store-BASE),
            "publication_va":va(publish-BASE),"root_offset":hex(root_offset),"allocation_size":size,
            "historical_root_68_candidate_disproved":True,"runtime_verified":False,
            "instructions":window(entry-BASE,0,end_va-entry)})
    child_base_source = pinned_source(0x03883970)
    for needle in ("&PTR_LAB_04b60c10","param_1[2] = 0","param_1[5] = 0",
                   "FUN_038e18e4(param_1 + 9)","*(undefined1 *)(param_1 + 0x1e) = 0","malloc(4000)"):
        assert needle in child_base_source, f"network child base source fingerprint missing: {needle}"
    for address,expected in ((0x0387EF38,"f30300aa"),(0x0387EF70,"01508052"),
         (0x0387EF8C,"f40300aa"),(0x0387EFA4,"73120094"),(0x0387EFB4,"082545f9"),
         (0x0387EFC0,"08410091"),(0x0387EFC4,"9f7e00f9"),(0x0387EFE4,"880200f9")):
        assert code[address-BASE-start:address-BASE-start+4].hex() == expected
    # V52: exact byte anchors from independently verified V50 focus window.
    # n is the byte at the incoming configuration pointer +8, not a proven player count.
    child_pool_rows=[]
    for field,free_field,count_field,sites in (
        (0x118,0x120,0x128,((0x0387F0E4,"000100f9"),(0x0387F134,"809200f9"),(0x0387F138,"992a01b9"))),
        (0x148,0x150,0x158,((0x0387F198,"000100f9"),(0x0387F1F0,"80aa00f9"),(0x0387F1F4,"995a01b9"))),
        (0x178,0x180,0x188,((0x0387F254,"000100f9"),(0x0387F2A4,"80c200f9"),(0x0387F2A8,"998a01b9")))):
        for address,expected in sites:
            actual=code[address-BASE-start:address-BASE-start+4].hex()
            assert actual == expected, f"child pool anchor {address:#x}: {actual} != {expected}"
        child_pool_rows.append({"buffer_offset":hex(field),"free_head_offset":hex(free_field),
            "count_offset":hex(count_field),"record_stride":0x78,"allocation_size_expression":"n*0xf0",
            "record_count_expression":"2*n","runtime_role_proven":False})
    for address,expected in ((0x0387EF98,"b5224039"),(0x0387F080,"a8de78d3"),
        (0x0387F084,"b97a1f53"),(0x0387F088,"161115cb"),(0x0387F11C,"0a0f8052"),
        (0x0387F2B0,"a8e279d3"),(0x0387F2B4,"161115cb")):
        actual=code[address-BASE-start:address-BASE-start+4].hex()
        assert actual == expected, f"child pool sizing anchor {address:#x}: {actual} != {expected}"
    # Bounded to the next known root method entry; collect the complete candidate body.
    child_factory_instructions=window(0x0387EF10-BASE,0,0x0387F48C-0x0387EF10)
    child_publication_candidates=[]
    for ins in child_factory_instructions:
        word=int.from_bytes(bytes.fromhex(ins["bytes"]),"little")
        if word & 0xffc00000 == 0xf9000000 and ((word>>5)&31)==19 and ((word>>10)&0xfff)*8==0x68:
            child_publication_candidates.append({"site_va":ins["va"],"bytes":ins["bytes"],
                "operands":ins["operands_rva"],"value_register":word&31,"runtime_verified":False})
    child_vptr_relocation=resolve_slot(0x04BCBA48)
    child_vptr_candidates=[("base",0x04B60C10)]
    if child_vptr_relocation["target_va"] is not None:
        child_vptr_candidates.append(("derived",int(child_vptr_relocation["target_va"],16)+0x10))
    child_slot_rows=[]
    for kind,vptr in child_vptr_candidates:
        for offset in (0x28,0x80,0xA0,0xA8,0x100,0x108,0x130,0x158,0x160,0x1B8,0x1D8,0x1F0,0x260):
            slot=resolve_slot(vptr+offset)
            child_slot_rows.append({"kind":kind,"vptr":hex(vptr),"offset":hex(offset),
                "slot_va":slot["slot_va"],"target_va":slot["target_va"],
                "target_in_text":slot["target_in_text"],"runtime_dispatch_proven":False,
                "instructions":slot["instructions"]})
    transport.update({"network_root_factory_correction_rows":root_factory_rows,
        "network_root_previous_three_candidates_disproved":True,
        "network_root_child_68_factory_candidate_va":"0x0387EF10",
        "network_child_base_constructor_source_confirmed":True,
        "network_child_factory_instructions":child_factory_instructions,
        "network_child_publication_candidates":child_publication_candidates,
        "network_child_vptr_relocation":child_vptr_relocation,"network_child_slot_candidates":child_slot_rows,
        "network_child_runtime_vptr_proven":False,"network_child_pool_rows":child_pool_rows,
        "network_child_pool_size_input_role_proven":False})
    print("V52 child factory summary:",json.dumps({"publication_candidates":child_publication_candidates,
        "vptr_relocation_target":child_vptr_relocation["target_va"],
        "slots":[{k:r[k] for k in ("kind","vptr","offset","target_va","target_in_text")} for r in child_slot_rows],
        "pool_rows":child_pool_rows},sort_keys=True))
    # V53: independent V52 artifact shows the final vptr differs from the intermediate one.
    for address,expected in (
        (0x0387EF38,"f30300aa"),(0x0387EF8C,"f40300aa"),(0x0387EFE4,"880200f9"),
        (0x0387F310,"802601f9"),(0x0387F370,"802a01f9"),(0x0387F37C,"882201f9"),
        (0x0387F384,"953e02b9"),(0x0387F388,"689a0090"),(0x0387F390,"082145f9"),
        (0x0387F3A0,"08410091"),(0x0387F3A4,"880200f9"),(0x0387F45C,"997202b9"),
        (0x0387F460,"803e01f9"),(0x0387F464,"743600f9"),(0x0387F468,"e00314aa"),
        (0x0387F46C,"880240f9"),(0x0387F474,"010940f9"),(0x0387F488,"20001fd6"),
        (0x0388BFD8,"087c40f9"),(0x0388BFF4,"8d854039"),(0x0388C01C,"800541a9"),
        (0x0388BE98,"c0854039"),(0x0388C258,"c0814039"),
        (0x0388B4D0,"14600891"),(0x0388B504,"ab1241b9"),(0x0388B518,"aa8e00f9")):
        actual=code[address-BASE-start:address-BASE-start+4].hex()
        assert actual == expected, f"child final factory anchor {address:#x}: {actual} != {expected}"
    assert child_vptr_relocation["target_va"] == "0x04B60E90"
    assert child_publication_candidates == [{"site_va":"0x0387F464","bytes":"743600f9",
        "operands":"x20, [x19, #0x68]","value_register":20,"runtime_verified":False}]
    final_vptr_relocation=resolve_slot(0x04BCBA40)
    assert final_vptr_relocation["target_va"] is not None
    final_vptr=int(final_vptr_relocation["target_va"],16)+0x10
    child_final_slots=[]
    for offset in (0,0x10,0x28,0x80,0xA0,0xA8,0x100,0x108,0x130,0x158,0x160,0x1B8,0x1D8,0x1F0,0x260):
        final=resolve_slot(final_vptr+offset)
        intermediate=resolve_slot(0x04B60EA0+offset)
        child_final_slots.append({"offset":hex(offset),"final_vptr":hex(final_vptr),
            "final_slot_va":final["slot_va"],"final_target_va":final["target_va"],
            "final_target_in_text":final["target_in_text"],"intermediate_target_va":intermediate["target_va"],
            "same_target":final["target_va"]==intermediate["target_va"] and final["target_va"] is not None,
            "runtime_dispatch_proven":False,"instructions":final["instructions"]})
    # Correct historical buffer/head labels: removal path pushes reclaimed records into +118.
    pool_corrected_rows=[{"pool":i,"free_head_offset":hex(a),"buffer_offset":hex(b),
        "capacity_offset":hex(c),"record_stride":0x78,"runtime_role_proven":False}
        for i,(a,b,c) in enumerate(((0x118,0x120,0x128),(0x148,0x150,0x158),(0x178,0x180,0x188)),1)]
    child_other_allocations=[
        {"buffer_offset":"0x248","secondary_pointer_offset":"0x250","boundary_pointer_offset":"0x240",
            "count_offset":"0x23c","allocation_size_expression":"n*0x70","link_stride":0x68,"runtime_role_proven":False},
        {"buffer_offset":"0x278","secondary_pointer_offset":"","boundary_pointer_offset":"",
            "count_offset":"0x270","allocation_size_expression":"(n+1)*0x10","link_stride":0x10,"runtime_role_proven":False}]
    intermediate_semantics=[
        {"offset":"0x130","target_va":"0x0388BFD0","meaning":"ordinal +21 lookup in manager +28/+30 list; fallback +78 record; returns tuple in X0/X1","runtime_verified":False},
        {"offset":"0x108","target_va":"0x0388BE00","meaning":"full tuple lookup returns member +21","runtime_verified":False},
        {"offset":"0x160","target_va":"0x0388C1C0","meaning":"full tuple lookup returns member +20","runtime_verified":False},
        {"offset":"0x1f0","target_va":"0x0388B4C0","meaning":"under mutex +218 unlink matching first-list records and recycle into +118","runtime_verified":False}]
    transport.update({"network_root_child_publication_static_verified":True,
        "network_root_child_publication_site_va":"0x0387F464",
        "network_child_intermediate_vptr_va":"0x04B60EA0",
        "network_child_final_vptr_relocation":final_vptr_relocation,
        "network_child_final_vptr_va":hex(final_vptr),
        "network_child_final_slot_rows":child_final_slots,
        "network_child_final_vptr_install_static_verified":True,
        "network_child_intermediate_semantics":intermediate_semantics,
        "network_child_pool_corrected_rows":pool_corrected_rows,
        "network_child_other_allocations":child_other_allocations,
        "network_child_final_slot_runtime_verified":False})
    print("V53 final vptr summary:",json.dumps({"publication":"0x0387F464",
        "final_vptr":hex(final_vptr),"slots":[{k:r[k] for k in ("offset","final_target_va","intermediate_target_va","same_target")} for r in child_final_slots]},sort_keys=True))
    # V54: pin final class dispatch and manager initialization, rather than intermediate class.
    assert final_vptr == 0x04B61F08
    assert all(r["final_target_in_text"] for r in child_final_slots)
    assert {r["offset"]:r["final_target_va"] for r in child_final_slots if not r["same_target"]} == {
        "0x0":"0x0389F20C","0x10":"0x0389F3B8","0x130":"0x0389F540"}
    for address,ns in (
        (0x0389F3B8, ("malloc(0x1d0)", "&PTR_LAB_04b611f0", "&PTR_LAB_04b61eb8", "*(uint *)(puVar4 + 0x34) = (uint)bVar2;", "*(undefined8 **)(param_1 + 0xf8) = puVar4;", "FUN_0388c7b0(puVar4);")),
        (0x0388C7B0, ("iVar15 = *(int *)(param_1 + 0x1a0);", "uVar3 = iVar2 - 1;", "malloc(uVar13 << 7)", "*(void **)(param_1 + 0x18) = pvVar6;", "*(void **)(param_1 + 0x20) = pvVar6;", "uVar13 * 0x78", "*(undefined4 *)(param_1 + 0x80) = 6;", "*(uint *)(param_1 + 0x158) = uVar16;", "*(uint *)(param_1 + 0x168) = uVar16;", "malloc(uVar13 * 0x30)", "*(uint *)(param_1 + 0x1a8) = uVar3;", "*(void **)(param_1 + 0x1b0) = pvVar6;")),
        (0x0389F100, ("param_1 + 0x218", "param_1 + 0x238", "param_1 + 0x23c", "*(long **)(param_1 + 0x248)", "*(long *)(param_1 + 0x248) = *plVar7;", "*(long *)(param_1 + 0x240)", "*(undefined2 *)(plVar7 + 2) = *(undefined2 *)(*plVar5 + 0x18);")),
    ):
        source=pinned_source(address)
        for needle in ns:
            assert needle in source, f"V54 source fingerprint {address:#x}: {needle}"
    for address,expected in ((0x0389F404,"013a8052"),(0x0389F41C,"003a8052"),
        (0x0389F424,"76224039"),(0x0389F434,"f50300aa"),(0x0389F43C,"f40300aa"),
        (0x0389F450,"087c00a9"),(0x0389F548,"087c40f9"),(0x0389F550,"0b2980b9"),
        (0x0389F564,"8d854039"),(0x0389F57C,"0a654239"),(0x0389F588,"0ce10191"),
        (0x0389F58C,"800541a9"),(0x0389F5B0,"08ed40f9"),(0x0389F5B8,"00000000")):
        actual=code[address-BASE-start:address-BASE-start+4].hex()
        assert actual==expected, f"V54 final dispatch anchor {address:#x}: {actual} != {expected}"
    # Source-proven publication, exact ELF store/call sites derived from the bounded function window.
    manager_factory_instructions=window(0x0389F3B8-BASE,0,0x0389F540-0x0389F3B8)
    manager_publish=[i for i in manager_factory_instructions if i["mnemonic"]=="str" and i["operands_rva"]=="x20, [x19, #0xf8]"]
    manager_init_calls=[i for i in manager_factory_instructions if direct(int.from_bytes(bytes.fromhex(i["bytes"]),"little"),int(i["rva"],16))==0x0388C7B0-BASE]
    # Source confirms the field/call, so fail loudly if an expected machine-code match is absent.
    assert len(manager_publish)==1 and len(manager_init_calls)==1
    manager_rows=[
        {"field":"0x1a0","role":"configuration n from Child+8","capacity_expression":"n","element_size":1},
        {"field":"0x18/0x20/0x10","role":"record free head/backing/pointer array","capacity_expression":"2*n-1","element_size":0x80},
        {"field":"0x158/0x160","role":"byte mapping capacity/buffer","capacity_expression":"n","element_size":1},
        {"field":"0x168/0x170","role":"byte mapping capacity/buffer","capacity_expression":"n","element_size":1},
        {"field":"0x1a8/0x1b0","role":"group capacity/buffer","capacity_expression":"2*n-1","element_size":0x30},
        {"field":"group+0x20/+0x28/+0x18","role":"group record free head/backing/pointer array","capacity_expression":"n-1","element_size":0x20},
    ]
    for offset in (0x28,0x38,0x48,0x58,0x68,0x128,0x138,0x148):
        manager_rows.append({"field":f"{offset:#x}/{offset+4:#x}/{offset+8:#x}",
            "role":"count/capacity/pointer array","capacity_expression":"2*n-1","element_size":8})
    for row in manager_rows: row["runtime_verified"]=False
    manager_slots=[]
    for offset in range(0,0x50,8):
        slot=resolve_slot(0x04B61EB8+offset)
        manager_slots.append({"offset":hex(offset),"slot_va":slot["slot_va"],"target_va":slot["target_va"],
            "target_in_text":slot["target_in_text"],"class_extent_proven":False,"instructions":slot["instructions"]})
    final_ordinal_rows=[
        {"stage":"read_manager","site_va":"0x0389F548","detail":"Child+f8"},
        {"stage":"scan_ordinal","site_va":"0x0389F564","detail":"manager+28/+30; member+21"},
        {"stage":"local_fallback","site_va":"0x0389F57C","detail":"manager+99 compares ordinal; record+78"},
        {"stage":"return_tuple","site_va":"0x0389F58C","detail":"LDP X0,X1,[record+10]"},
        {"stage":"missing_ordinal","site_va":"0x0389F5B0","detail":"child+1d8(0), followed by UDF; not a safe arbitrary query"}]
    for row in final_ordinal_rows: row["runtime_verified"]=False
    transport.update({"network_child_final_dispatch_static_verified":True,
        "network_member_manager_factory_static_verified":True,"network_member_manager_vptr_va":"0x04B61EB8",
        "network_member_manager_publication":manager_publish[0],"network_member_manager_initializer_call":manager_init_calls[0],
        "network_member_manager_layout_rows":manager_rows,"network_member_manager_slot_prefix":manager_slots,
        "network_final_ordinal_rows":final_ordinal_rows,"network_member_manager_runtime_verified":False,
        "network_child_fourth_pool_consumer_source_confirmed":True})
    print("V54 manager summary:",json.dumps({"publish":manager_publish[0],"initialize":manager_init_calls[0],
        "slots":[{k:r[k] for k in ("offset","target_va","target_in_text")} for r in manager_slots]},sort_keys=True))
    # V55: verify V54 manager publication and event dispatch source fingerprints.
    assert manager_publish[0]["va"] == "0x0389F510"
    assert manager_init_calls[0]["va"] == "0x0389F51C"
    for address,expected in ((0x0389F510,"747e00f9"),(0x0389F51C,"a5b4ff17"),
        (0x0388E274,"38cc40a9"),(0x0388E2C0,"2c0b40f9"),
        (0x0388E2CC,"2c634039"),(0x0388E2D8,"2c674039"),
        (0x0388F7A8,"2a0040f9"),(0x0388F7CC,"0c015ff8"),
        (0x0388F7D8,"0c815f38"),(0x0388F884,"ad818039")):
        assert code[address-BASE-start:address-BASE-start+4].hex() == expected, f"V55 anchor {address:#x}"
    dispatch_source=pinned_source(0x03885A70)
    for needle in ("switch(*(undefined4 *)(param_2 + 0x18))","*param_1 + 0x278",
        "*param_1 + 0x288","*param_1 + 0x298","*param_1 + 0x2a8","*param_1 + 0x2b0",
        "*param_1 + 0x2b8","*param_1 + 0x2c0","*param_1 + 0x2c8","*param_1 + 0x2d8",
        "*param_1 + 0x2e0","FUN_0388d4f0(param_1[0x1f])","(*pcVar5)(param_1,param_2)"):
        assert needle in dispatch_source, f"V55 dispatch source: {needle}"
    update_source=pinned_source(0x038847A0)
    for needle in ("switch((int)plVar19[-10])","*param_1 + 0x280","*param_1 + 0x290",
                   "*param_1 + 0x2a0","FUN_03885a70(param_1,plVar11)"):
        assert needle in update_source, f"V55 update source: {needle}"
    event_dispatch_rows=[]
    for event,offset in ((0,0x278),(1,0x278),(2,0x278),(3,0x288),(5,0x298),(6,0x2a8),
                         (7,0x2b0),(8,0x2b8),(9,0x2c0),(10,0x2c8),(11,0x2d8),(12,0x2e0)):
        slot=resolve_slot(final_vptr+offset)
        event_dispatch_rows.append({"dispatcher_va":"0x03885A70","event_type":event,"slot_offset":hex(offset),
            "target_va":slot["target_va"],"target_in_text":slot["target_in_text"],
            "conditional_preprocessing":event in (0,1),"runtime_event_semantics_proven":False,
            "instructions":slot["instructions"]})
    for event,offset in ((0,0x280),(1,0x280),(3,0x290),(5,0x2a0)):
        slot=resolve_slot(final_vptr+offset)
        event_dispatch_rows.append({"dispatcher_va":"0x038847A0","event_type":event,"slot_offset":hex(offset),
            "target_va":slot["target_va"],"target_in_text":slot["target_in_text"],
            "conditional_preprocessing":True,"runtime_event_semantics_proven":False,"instructions":slot["instructions"]})
    event_slot_prefix=[]
    for offset in range(0x270,0x2e8,8):
        slot=resolve_slot(final_vptr+offset)
        event_slot_prefix.append({"offset":hex(offset),"target_va":slot["target_va"],"target_in_text":slot["target_in_text"],
            "instructions":slot["instructions"],"class_extent_proven":False})
    # The manager update prefix reads an incoming event tuple, not an initial key producer.
    manager_query_rows=[
        {"entry_va":"0x0388E250","slot":"0x10","meaning":"reads input+8/+16 tuple; matches member+10/+18/+19","key_origin_proven":False},
        {"entry_va":"0x0388F7A0","slot":"0x18","meaning":"group lookup key and B, local full-tuple fallback","key_origin_proven":False},
        {"entry_va":"0x0388F840","slot":"0x20","meaning":"build mask from member+20 and local fallback","key_origin_proven":False}]
    manager_event_body=window(0x0388E250-BASE,0,0x800)
    manager_event_stores=[i for i in manager_event_body if i["mnemonic"].startswith(("str","stp","stur"))]
    transport.update({"network_member_manager_publication_instruction_verified":True,
        "network_event_dispatch_rows":event_dispatch_rows,"network_event_slot_prefix":event_slot_prefix,
        "network_manager_query_rows":manager_query_rows,"network_manager_event_body":manager_event_body,
        "network_manager_event_store_candidates":manager_event_stores,
        "network_member_initial_key_producer_proven":False,"network_airport_event_type_mapping_proven":False})
    print("V55 event dispatch summary:",json.dumps({"rows":[{k:r[k] for k in ("dispatcher_va","event_type","slot_offset","target_va","target_in_text")} for r in event_dispatch_rows]},sort_keys=True))
    # V56: exact V55 artifact instruction evidence. Numeric states are not airport events.
    expected_event_targets=(0x0389EC60,0x03885F40,0x038867A0,0x038874E0,0x03887AA0,
        0x03887CA0,0x03887E88,0x03887EC0,0x038880B0,0x038882A0,0x038883A0,
        0x03888930,0x03888AF0,0x03888CE0,0x03889220)
    assert tuple(int(r["target_va"],16) for r in event_slot_prefix)==expected_event_targets
    assert all(r["target_in_text"] for r in event_slot_prefix)
    for address,expected in (
        (0x0388E334,"f80e01f8"),(0x0388E338,"f3120079"),(0x0388E33C,"e8821fb8"),
        (0x0388E350,"68fcff97"),(0x0388E36C,"08dd40f9"),(0x0388E6E8,"280b00b9"),
        (0x0388E6EC,"81fbff97"),(0x0388E780,"c8000094"),(0x0388E908,"a8a640a9"),
        (0x0388E90C,"280f01f8"),(0x0388E914,"29130079"),(0x0388E918,"3a430039"),
        (0x0388E91C,"3c470039"),(0x0388E920,"28831fb8"),(0x0388E944,"ebfaff97"),
        (0x0389ECC0,"9f620079"),(0x0389ECCC,"801600f9"),(0x0389ECD4,"682240f9"),
        (0x0389ECDC,"9f320079"),(0x0389ECF0,"880a00f9"),
        (0x03887CD4,"82008052"),(0x03887CE0,"00013fd6"),(0x03887EF4,"42008052"),
        (0x03887F00,"00013fd6"),(0x038880E4,"62008052"),(0x038880F0,"00013fd6"),
        (0x03887EA4,"e71b0094"),(0x03888308,"b5008052"),(0x03888B5C,"9f3a02b9")):
        actual=code[address-BASE-start:address-BASE-start+4].hex()
        assert actual==expected, f"V56 anchor {address:#x}: {actual} != {expected}"
    member_write_rows=[
        {"site_va":"0x0388E334","field":"+0x10","role":"matched record Key from X24 (incoming event+8)"},
        {"site_va":"0x0388E338","field":"+0x18","role":"matched record companion pair"},
        {"site_va":"0x0388E33C","field":"+0x08","role":"state 1 on existing state0/request1 path"},
        {"site_va":"0x0388E6E8","field":"+0x08","role":"state 3 write"},
        {"site_va":"0x0388E90C","field":"+0x10","role":"selected record Key from event+8"},
        {"site_va":"0x0388E914","field":"+0x18","role":"selected record companion pair"},
        {"site_va":"0x0388E918","field":"+0x20","role":"selected record index byte"},
        {"site_va":"0x0388E91C","field":"+0x21","role":"selected record second index byte"},
        {"site_va":"0x0388E920","field":"+0x08","role":"selected record requested state"}]
    state_dispatch_rows=[
        {"event_type":5,"entry_va":"0x03887CA0","requested_state":4,"site_va":"0x03887CE0"},
        {"event_type":6,"entry_va":"0x03887EC0","requested_state":2,"site_va":"0x03887F00"},
        {"event_type":7,"entry_va":"0x038880B0","requested_state":3,"site_va":"0x038880F0"}]
    key_source_rows=[
        {"site_va":"0x0389ECCC","destination":"Child+0x28","source":"return from Root+0x60 virtual+0x78"},
        {"site_va":"0x0389ECF0","destination":"Child+0x10","source":"qword from X19+0x40; X19 loaded from prior call result+0x98"},
        {"site_va":"0x0389ECC0","destination":"Child+0x30","source":"zero companion pair"},
        {"site_va":"0x0389ECDC","destination":"Child+0x18","source":"zero companion pair"}]
    for row in member_write_rows+state_dispatch_rows+key_source_rows:
        row["runtime_verified"]=False
    # Expand the local identity initialization window; no complete reaching-definition claim.
    key_init_body=window(0x0389EC60-BASE,0,0x600)
    key_init_calls=[]
    for ins in key_init_body:
        target=direct(int.from_bytes(bytes.fromhex(ins["bytes"]),"little"),int(ins["rva"],16))
        if target is not None and start<=target<end:
            key_init_calls.append({"site_va":ins["va"],"target_va":va(target),
                "kind":ins["mnemonic"],"instructions":window(target,0,0x100)})
    transport.update({"network_event_slots_static_verified":True,
        "network_member_record_write_rows":member_write_rows,
        "network_event_manager_state_dispatch_rows":state_dispatch_rows,
        "network_child_key_source_rows":key_source_rows,
        "network_child_key_initialization_body":key_init_body,
        "network_child_key_initialization_calls":key_init_calls,
        "network_key_generation_algorithm_proven":False,
        "network_member_record_writes_static_verified":True})
    print("V56 local key sources:",json.dumps({"sources":key_source_rows,"calls":[{k:r[k] for k in ("site_va","target_va","kind")} for r in key_init_calls]},sort_keys=True))
    # V57: independently audited V56 artifact anchors. Direct final vptr, not intermediate GOT.
    for address,expected in ((0x0387EE78,"689a00b0"),(0x0387EE80,"08f143f9"),
        (0x0387EE88,"08410091"),(0x0387EE8C,"887e00a9"),(0x0387EEE4,"089700d0"),
        (0x0387EEE8,"08411391"),(0x0387EEF0,"08410091"),(0x0387EEF4,"880200f9"),
        (0x0387EEF8,"743200f9"),(0x0389EC90,"089900f0"),(0x0389EC94,"088942f9"),
        (0x0389EC98,"000140f9"),(0x0389EC9C,"bd6e2897"),(0x0389ECA4,"134c40f9"),
        (0x0389ECB0,"003140f9"),(0x0389ECB8,"083d40f9"),(0x0389ECBC,"00013fd6"),
        (0x0389ECD4,"682240f9"),(0x002BA790,"003440f9"),(0x002BA794,"c0035fd6")):
        actual=code[address-BASE-start:address-BASE-start+4].hex()
        assert actual==expected, f"V57 anchor {address:#x}: {actual} != {expected}"
    for address,ns in (
        (0x002BA790, ("return *(undefined8 *)(param_1 + 0x68);",)),
        (0x0027147C, ("FUN_002ba790(DAT_04c61168)", "*plVar2 + 0x50", "*(long *)(lVar3 + 0x40) == param_2[2]",)),
        (0x002753D0, ("PTR_DAT_04bc1510", "*(long *)(lVar2 + 0x98) != 0", "*plVar3 + 0x38", "*plVar3 + 0x60", "*(byte *)(lVar2 + 0x38) < 0x20", "*(undefined4 *)(lVar2 + 0x4c) = 7;",)),
        (0x0389FA60, ("*(long *)PTR_DAT_04bc1510", "FUN_002ba790(lVar4)", "*plVar2 + 0x38", "FUN_002bcda8(local_68,uVar1,param_1,param_2,param_3)",)),
    ):
        source=pinned_source(address)
        for needle in ns:
            assert needle in source, f"V57 source {address:#x}: {needle}"
    root60_final_vptr=0x04B604E0
    assert adrp_page(0xd0009708,0x0387EEE4-BASE)+0x4d0+0x10+BASE==root60_final_vptr
    root60_intermediate=resolve_slot(0x04BCB7E0)
    identity_global=resolve_slot(0x04BC1510)
    root60_slots=[]
    for offset in range(0,0xA8,8):
        final=resolve_slot(root60_final_vptr+offset)
        root60_slots.append({"offset":hex(offset),"slot_va":final["slot_va"],
            "target_va":final["target_va"],"target_in_text":final["target_in_text"],
            "class_extent_proven":False,"instructions":final["instructions"]})
    root60_key_slot=next(r for r in root60_slots if r["offset"]=="0x78")
    assert root60_key_slot["target_in_text"]
    key_getter_entry=int(root60_key_slot["target_va"],16)-BASE
    root60_key_getter_body=window(key_getter_entry,0,0x300)
    identity_chain=[
        {"site_va":"0x0389EC94","operation":"GOT load","field":"04BC1510","runtime_verified":False},
        {"site_va":"0x0389EC98","operation":"global object dereference","field":"+0","runtime_verified":False},
        {"site_va":"0x0389EC9C","operation":"call accessor 002BA790","field":"+0x68","runtime_verified":False},
        {"site_va":"0x0389ECA4","operation":"identity record dereference","field":"+0x98","runtime_verified":False},
        {"site_va":"0x0389ECD4","operation":"read record key","field":"+0x40","runtime_verified":False},
        {"site_va":"0x0389ECF0","operation":"write child key","field":"+0x10","runtime_verified":False}]
    identity_consumer_rows=[
        {"entry_va":"0x0027147C","lookup_slot":"0x50","meaning":"index lookup; record+40 equals event key; DAT_04c61168 source","runtime_verified":False},
        {"entry_va":"0x002753D0","lookup_slot":"0x38/0x60","meaning":"key query then descriptor query; record+38 bounded index; state+4c set 7","runtime_verified":False},
        {"entry_va":"0x0389FA60","lookup_slot":"0x38","meaning":"key existence gate before 002bcda8 call","runtime_verified":False}]
    transport.update({"network_root60_final_vptr_static_verified":True,
        "network_root60_final_vptr_va":"0x04B604E0","network_root60_intermediate_relocation":root60_intermediate,
        "network_root60_slot_prefix":root60_slots,"network_root60_key_slot":root60_key_slot,
        "network_root60_key_getter_body":root60_key_getter_body,"network_identity_global_relocation":identity_global,
        "network_identity_accessor_static_verified":True,"network_identity_chain_rows":identity_chain,
        "network_identity_consumer_rows":identity_consumer_rows,"network_identity_record_writer_proven":False,
        "network_identity_persistent_player_id_proven":False})
    print("V57 identity summary:",json.dumps({"global":identity_global["target_va"],
        "root60_intermediate":root60_intermediate["target_va"],"root60_key_slot":root60_key_slot["target_va"],
        "root60_slots":[{k:r[k] for k in ("offset","target_va","target_in_text")} for r in root60_slots],
        "getter_prefix":root60_key_getter_body[:16]},sort_keys=True))
    # V58: verified V57 artifact and source-backed writers of second Key fields.
    assert identity_global["target_va"]=="0x04C61168"
    assert root60_intermediate["target_va"]=="0x04B600C0"
    assert root60_key_slot["target_va"]=="0x0387C92C"
    assert sum(r["target_in_text"] for r in root60_slots)==18
    for address,expected in ((0x0387C93C,"339f0090"),(0x0387C940,"73223d91"),
        (0x0387C944,"680240f9"),(0x0387C948,"480100b4"),(0x0387C94C,"089f00f0"),
        (0x0387C950,"08c12e91"),(0x0387C954,"000140f9"),(0x0387C95C,"439b2697"),
        (0x0387C960,"e80340b9"),(0x0387C964,"a8000034"),(0x0387C970,"e0031faa"),
        (0x0387C97C,"6d7a2897"),(0x0387C988,"1f0d0071"),(0x0387C98C,"a1000054"),
        (0x0387C99C,"597d2817"),(0x0387C9A0,"007c40f9"),(0x0387C9B0,"c0035fd6")):
        actual=code[address-BASE-start:address-BASE-start+4].hex()
        assert actual==expected, f"V58 anchor {address:#x}: {actual} != {expected}"
    for address,needles in (
        (0x00223668, ("FUN_002296c4(param_1,param_2 + 0x4c)",)),
        (0x0029B330, ("*(int *)(param_1 + 0xd8) - 2U < 6", "*(int *)(param_1 + 0xd4) + -1",)),
        (0x0029BF00, ("*(long *)(param_1 + 0x70) != 0", "*(undefined8 *)(param_1 + 0x100)",)),
        (0x002950B4, ("*(long *)PTR_DAT_04bcb8b8", "FUN_002610a0(&local_f0,uVar11,local_e0,uVar10)", "*(undefined8 *)(lVar14 + 0x100) = 0", "*(long *)(lVar14 + 0xf8) = local_e0[0]", "*(long *)(lVar14 + 0x100) = local_e0[0]", "FUN_0029c5b4(lVar14,2)",)),
        (0x002610A0, ("*(long *)(lVar2 + 0x10) != param_4", "*param_3 = *(undefined8 *)(lVar2 + 0x10)", "param_3[1] = uVar1", "*(undefined8 *)(lVar2 + 0x18)",)),
        (0x002B43EC, ("return *(undefined8 *)(param_1 + 0x68);",)),
    ):
        source=pinned_source(address)
        for needle in needles:
            assert needle in source, f"V58 source {address:#x}: {needle}"
    root60_session_global=resolve_slot(0x04BCB8B8)
    root60_gate_global=resolve_slot(0x04BCB8C0)
    assert root60_session_global["target_va"]=="0x04C60F48"
    assert root60_gate_global["target_va"]=="0x04C5FBB0"
    root60_return_rows=[
        {"site_va":"0x0387C970","condition":"global null","source":"zero"},
        {"site_va":"0x0387C9A0","condition":"result nonzero or classified state != 3","source":"session+0xf8"},
        {"site_va":"0x0387C99C","condition":"result zero and classified state == 3","source":"0029bf00: session+0x100 if +0x70 nonnull else zero"}]
    root60_writer_rows=[
        {"entry_va":"0x002950B4","field":"0xf8","value_source":"local_e0[0] from 002610a0 lookup","condition":"changed ordinary key"},
        {"entry_va":"0x002950B4","field":"0x100","value_source":"local_e0[0] from 002610a0 lookup","condition":"alternate branch"},
        {"entry_va":"0x002950B4","field":"0x100","value_source":"zero","condition":"state+0x90 is 9 or 10"}]
    root60_lookup_rows=[
        {"entry_va":"0x002B43EC","operation":"descriptor+0x68 key read"},
        {"entry_va":"0x002610A0","operation":"list node+0x10 equality with requested key, returns +0x10/+0x18 pair"},
        {"entry_va":"0x002950B4","operation":"successful lookup feeds ordinary or alternate key field"}]
    for row in root60_return_rows+root60_writer_rows+root60_lookup_rows: row["runtime_verified"]=False
    key_writer_body=window(0x002950B4-BASE,0,0x700)
    key_writer_store_candidates=[]
    for ins in key_writer_body:
        decoded=scalar_unsigned_store(int.from_bytes(bytes.fromhex(ins["bytes"]),"little"))
        if decoded is not None and decoded[0] in (0xf8,0x100):
            key_writer_store_candidates.append({"site_va":ins["va"],"bytes":ins["bytes"],"operands":ins["operands_rva"],
                "offset":hex(decoded[0]),"base_register":decoded[2],"object_provenance_proven":False})
    transport.update({"network_root60_key_getter_static_verified":True,
        "network_root60_session_global":root60_session_global,"network_root60_gate_global":root60_gate_global,
        "network_root60_return_rows":root60_return_rows,"network_root60_writer_rows":root60_writer_rows,
        "network_root60_lookup_rows":root60_lookup_rows,"network_root60_writer_body":key_writer_body,
        "network_root60_writer_store_candidates":key_writer_store_candidates,
        "network_root60_key_pair_source_writer_confirmed":True,
        "network_root60_original_key_generator_proven":False})
    print("V58 key pair writer summary:",json.dumps({"session":root60_session_global["target_va"],
        "gate":root60_gate_global["target_va"],"stores":key_writer_store_candidates},sort_keys=True))
    # V59: V58 evidence + source fingerprints; notification labels are research names only.
    for address,expected in ((0x002950D8,"b84902d0"),(0x002950E0,"185f44f9"),
        (0x002950E8,"140340f9"),(0x00295158,"a57c0094"),(0x00295164,"ce5dff97"),
        (0x00295174,"cb2fff97"),(0x002951E8,"9f8200f9"),(0x00295220,"a02fff97"),
        (0x002952C0,"e10b40f9"),(0x002952D0,"818200f9"),(0x00295390,"887e40f9"),
        (0x0029539C,"e00314aa"),(0x002953A0,"41008052"),(0x002953A4,"827e00f9"),
        (0x002953A8,"831c0094"),(0x002953B8,"7f1c0094")):
        actual=code[address-BASE-start:address-BASE-start+4].hex()
        assert actual==expected, f"V59 anchor {address:#x}: {actual} != {expected}"
    assert {r["site_va"] for r in key_writer_store_candidates}=={"0x002951E8","0x002952D0","0x002953A4"}
    assert all(r["base_register"]==20 for r in key_writer_store_candidates)
    for address,needles in (
        (0x0029C5B4, ("if (param_2 != 2)", "*(int *)(param_1 + 0xd8) - 2U < 6", "(**(code **)(param_1 + 0xa0))(param_2,param_3,*(undefined8 *)(param_1 + 0xa8))",)),
        (0x002212E4, ("*(uint *)(param_1 + 8) < 9", "0xfeU >>",)),
        (0x0029D210, ("*(long *)(param_2 + 0xf8) = param_4;", "FUN_0029c5b4(param_2,2,param_4)", "(**(code **)(param_2 + 0xa0))(4,uVar6,*(undefined8 *)(param_2 + 0xa8))",)),
        (0x00294D70, ("FUN_0029c5b4(lVar12,1,lVar6)", "FUN_00292030(*(undefined8 *)(lVar12 + 0xb8),lVar6,0)", "FUN_0029c5b4(lVar12,iVar1,0)",)),
        (0x0023D010, ("FUN_002ba788(*(undefined8 *)puVar6)", "FUN_002b43ec(lVar12 + 8)", "FUN_0029d210(auStack_40,lVar11,uVar8,uVar10)",)),
        (0x0023D7EC, ("FUN_002b43ec(auStack_d0)", "FUN_002415c4(uVar8,auStack_d0)", "FUN_0029d210(&local_110,lVar7,uVar2,lVar5)",)),
        (0x002BA788, ("return *(undefined8 *)(param_1 + 0x70);",)),
        (0x0026C89C, ("return *(undefined8 *)(param_1 + 0x360);",)),
        (0x002B415C, ("*(undefined8 *)(param_1 + 0x68) = *(undefined8 *)(param_2 + 0x68);", "*(undefined8 *)(param_1 + 0x70) = *(undefined8 *)(param_2 + 0x70);", "*(undefined4 *)(param_1 + 0x78) = *(undefined4 *)(param_2 + 0x78);",)),
        (0x002415C4, ("FUN_002b415c(param_1 + 0x1e0)",)),
    ):
        source=pinned_source(address)
        for needle in needles:
            assert needle in source, f"V59 source {address:#x}: {needle}"
    notification_rows=[
        {"entry_va":"0x0029C5B4","event_type":"2","role":"conditional notification; object state and +d8 gate"},
        {"entry_va":"0x0029C5B4","event_type":"other","role":"callback +a0 if nonnull; context +a8"},
        {"entry_va":"0x002950B4","event_type":"2","role":"ordinary key changed; call after +f8 write"},
        {"entry_va":"0x0029D210","event_type":"2","role":"conditional +f8 replacement with incoming param4"},
        {"entry_va":"0x0029D210","event_type":"4","role":"direct callback with +100 or zero"},
        {"entry_va":"0x00294D70","event_type":"1","role":"callback before clearing key-associated entries"},
        {"entry_va":"0x00294D70","event_type":"computed","role":"additional notification after processing"}]
    descriptor_rows=[
        {"entry_va":"0x002BA788","role":"manager+70 descriptor container accessor"},
        {"entry_va":"0x002B43EC","role":"descriptor+68 key accessor"},
        {"entry_va":"0x002B415C","role":"copy descriptor+68/+70/+78; not initial generator"},
        {"entry_va":"0x002415C4","role":"copy adapter to owner+1e0"},
        {"entry_va":"0x0023D010","role":"local descriptor read -> virtual+f8 and 0029d210"},
        {"entry_va":"0x0023D7EC","role":"case4 descriptor read -> virtual+f8, copy, conditional 0029d210"},
        {"entry_va":"0x0026C89C","role":"manager+360 identity-list accessor"}]
    for row in notification_rows+descriptor_rows: row["runtime_verified"]=False
    # Collect candidates only; field offset alone does not establish object identity.
    notification_windows=[]
    for entry,size in ((0x0029C5B4,0xB0),(0x0029D210,0x730),(0x00294D70,0x344),
                       (0x0023D010,0x700),(0x0023D7EC,0x700),(0x002B415C,0x80)):
        rows=window(entry-BASE,0,size)
        notification_windows.append({"entry_va":va(entry-BASE),"instructions":rows,
            "store_candidates":[i for i in rows if i["mnemonic"].startswith(("str","stur","stp"))],
            "function_boundary_proven":False})
    transport.update({"network_root60_writer_sites_static_verified":True,
        "network_session_notification_source_verified":True,"network_session_notification_rows":notification_rows,
        "network_descriptor_propagation_rows":descriptor_rows,"network_session_notification_windows":notification_windows,
        "network_session_callback_registration_proven":False,"network_descriptor_initial_key_proven":False,
        "network_session_event_runtime_verified":False})
    print("V59 notification summary:",json.dumps({"notifications":notification_rows,"descriptor":descriptor_rows},sort_keys=True))
    # V60: source-backed callback registration, teardown, index adapter and mapper.
    for address,needles in (
        (0x0029C204, ("*(long *)(param_2 + 0xa0) == 0", "*(undefined8 *)(param_2 + 0xa0) = param_3;", "*(undefined8 *)(param_2 + 0xa8) = param_4;", "local_24 = 0x10c08;",)),
        (0x0387A040, ("FUN_00298af4(local_40,&local_30)", "FUN_0029c204(local_40,*(undefined8 *)PTR_DAT_04bcb8b8,FUN_0387a140,0)", "FUN_0029c7a0(*(undefined8 *)puVar1,PTR_LAB_04bcb858)",)),
        (0x0387A140, ("param_1 < 0x19", "&DAT_0419935c", "local_1c = 10", "FUN_0387b7d0(&local_1c,&local_18)",)),
        (0x0029C25C, ("*(undefined8 *)(param_1 + 0xa0) = 0;", "*(undefined8 *)(param_1 + 0xa8) = 0;",)),
        (0x0387AC90, ("FUN_0029c25c(DAT_04c60f48)", "FUN_0029962c()",)),
        (0x0387B7D0, ("switch(*param_1)", "FUN_0389f100(*(undefined8 *)(*(long *)puVar7 + 0x68))", "FUN_03889280(uVar15,&local_f8)", "FUN_0387b7d0(&local_80,&local_70)", "FUN_0029cb54(&local_f8,*(undefined8 *)puVar8,*param_2)",)),
        (0x00299698, ("*(undefined8 *)(param_1 + 0xa0) = 0;", "*(undefined8 *)(param_1 + 0xa8) = 0;", "*(undefined8 *)(param_1 + 0xf8) = 0;", "*(undefined8 *)(param_1 + 0x100) = 0;",)),
        (0x0029C6B4, ("FUN_002ba324(local_40,*(undefined8 *)PTR_DAT_04bc1510,&local_28,param_2)", "(**(code **)(lVar1 + 0xa0))(param_1,uVar2,*(undefined8 *)(lVar1 + 0xa8))",)),
        (0x002BA324, ("uVar1 == 0xff", "uVar1 == 0xfe", "uVar1 == 0xfd", "*(long **)(param_2 + 0x68)", "*plVar2 + 0x80",)),
        (0x00298AF4, ("FUN_00299698(pbVar9,param_2)", "DAT_04c60f48 = pbVar9;",)),
    ):
        source=pinned_source(address)
        for needle in needles:
            assert needle in source, f"V60 source {address:#x}: {needle}"
    # Independent V59 artifact pins the callback calling convention and descriptor copy.
    for address,expected in ((0x0029C5C0,"f30302aa"),(0x0029C5C4,"f403012a"),
        (0x0029C5C8,"f50300aa"),(0x0029C634,"a35240f9"),(0x0029C638,"030100b4"),
        (0x0029C63C,"a25640f9"),(0x0029C640,"e003142a"),(0x0029C644,"e10313aa"),
        (0x0029C654,"60001fd6"),(0x002B4198,"883640f9"),(0x002B419C,"683600f9"),
        (0x002B41A0,"883a40f9"),(0x002B41A4,"683a00f9"),(0x002B41A8,"887a40b9"),
        (0x002B41AC,"687a00b9")):
        actual=code[address-BASE-start:address-BASE-start+4].hex()
        assert actual==expected, f"V60 anchor {address:#x}: {actual} != {expected}"
    callback_map_va=0x0419935C
    # V60 failed because the ELF VA helper returned no 100-byte range.
    # The pinned decompressed NSO is the authoritative runtime-relative data image.
    mapper_rows=window(0x0387A140-BASE,0,0x50)
    mapper_refs=[]
    for i,ins in enumerate(mapper_rows):
        word=int.from_bytes(bytes.fromhex(ins["bytes"]),"little")
        pc=int(ins["rva"],16)
        for follow in mapper_rows[i+1:i+5]:
            address=adjacent_address(word,int.from_bytes(bytes.fromhex(follow["bytes"]),"little"),pc)
            if address is not None:
                mapper_refs.append({"adrp_va":ins["va"],"add_va":follow["va"],"target_va":va(address)})
    print("V61 mapper addressing:",json.dumps({"refs":mapper_refs,"instructions":mapper_rows,
        "elf_base":hex(base),"segments":segments},sort_keys=True))
    assert any(r["target_va"]=="0x0419935C" for r in mapper_refs), "notification map address not confirmed by mapper instructions"
    callback_map_rva=callback_map_va-BASE
    assert any(s["type"]=="rodata" and int(s["va"],16)<=callback_map_rva and
        callback_map_rva+100<=int(s["va"],16)+s["length"] for s in segments), "notification map outside NSO rodata"
    callback_map_raw=raw(callback_map_rva,25*4)
    assert len(callback_map_raw)==100
    callback_map_elf_raw=get_bytes_va(elf,es,base+callback_map_rva,100)
    if callback_map_elf_raw is not None:
        assert callback_map_elf_raw==callback_map_raw, "mapped ELF/NSO notification table mismatch"
    callback_map_values=struct.unpack("<25I",callback_map_raw)
    callback_map_rows=[{"input_notification":i,"mapped_event":v,
        "table_entry_va":va(callback_map_va-BASE+i*4),"runtime_event_semantics_proven":False}
        for i,v in enumerate(callback_map_values)]
    callback_map_rows.append({"input_notification":">=25","mapped_event":10,
        "table_entry_va":"","runtime_event_semantics_proven":False})
    registration_rows=[
        {"entry_va":"0x00299698","role":"initialize callback and context to zero"},
        {"entry_va":"0x00298AF4","role":"initialize and publish global session"},
        {"entry_va":"0x0387A040","role":"register callback 0387A140 with context zero"},
        {"entry_va":"0x0029C204","role":"store callback/context if slot empty; otherwise 0x10c08"},
        {"entry_va":"0x0029C25C","role":"clear callback and context"},
        {"entry_va":"0x0387AC90","role":"unregister during teardown"},
        {"entry_va":"0x0029C6B4","role":"convert index to key before gated callback"},
        {"entry_va":"0x002BA324","role":"special fd/fe/ff return zero; otherwise container virtual+80"},
        {"entry_va":"0x0387A140","role":"translate 25 notification values; forward to 0387b7d0"}]
    for row in registration_rows: row["runtime_verified"]=False
    consumer_rows=[
        {"mapped_event":4,"role":"0389f100 and queue event 8 via 03889280"},
        {"mapped_event":5,"role":"conditional key getter and queue event 9"},
        {"mapped_event":6,"role":"queue event 10"},
        {"mapped_event":7,"role":"queue event 11; redispatch type 2 on key mismatch"},
        {"mapped_event":9,"role":"conditional 0029cb54"},
        {"mapped_event":10,"role":"root+30 error/status latch 9; early return"}]
    for row in consumer_rows: row["runtime_verified"]=False
    callback_windows=[]
    for entry,size in ((0x0029C204,0x58),(0x0029C25C,8),(0x0387A040,0x100),(0x0387A140,0x50),(0x0387B7D0,0x700),(0x0029C6B4,0xF0)):
        rows=window(entry-BASE,0,size)
        callback_windows.append({"entry_va":va(entry-BASE),"instructions":rows,
            "direct_edges":[{"site_va":i["va"],"target_va":va(t)} for i in rows
                if (t:=direct(int.from_bytes(bytes.fromhex(i["bytes"]),"little"),int(i["rva"],16))) is not None],
            "function_boundary_proven":False})
    transport.update({"network_session_callback_registration_proven":True,
        "network_session_callback_static_target_va":"0x0387A140","network_session_callback_static_context":0,
        "network_session_callback_registration_rows":registration_rows,
        "network_session_callback_map_rows":callback_map_rows,"network_session_callback_map_sha256":sha(callback_map_raw),
        "network_session_mapped_consumer_rows":consumer_rows,"network_session_callback_windows":callback_windows,
        "network_session_callback_runtime_verified":False})
    print("V60 callback mapping:",json.dumps({"table_va":"0x0419935C","values":callback_map_values,
        "sha256":sha(callback_map_raw),"target":"0x0387A140"},sort_keys=True))
    # V61: source-proven event queue destinations, not inferred airport semantics.
    for address,needles in (
        (0x03889280, ("*(int *)(param_1 + 0x140) < *(int *)(param_1 + 0x158)", "*(long *)(param_1 + 0x148) = *plVar8;", "plVar7 = (long *)(param_1 + 0x130);", "*(int *)(param_1 + 0x140) = *(int *)(param_1 + 0x140) + 1;", "plVar8 = (long *)0x0;", "*(undefined4 *)(plVar8 + 3) = *(undefined4 *)(param_2 + 0x18);",)),
        (0x03889440, ("*(undefined8 *)(param_1 + 0x198) = uVar4;", "*(undefined4 *)(param_1 + 0x1a8) = *(undefined4 *)(param_2 + 0x18);", "*(int *)(param_1 + 0x1c8)",)),
        (0x03889A40, ("*(int *)(param_1 + 0x170) < *(int *)(param_1 + 0x188)", "*(long *)(param_1 + 0x178) = *plVar8;", "plVar7 = (long *)(param_1 + 0x160);", "*(int *)(param_1 + 0x170) = *(int *)(param_1 + 0x170) + 1;", "plVar8 = (long *)0x0;", "*(undefined4 *)(plVar8 + 3) = *(undefined4 *)(param_2 + 0x18);",)),
    ):
        source=pinned_source(address)
        for needle in needles:
            assert needle in source, f"V61 source {address:#x}: {needle}"
    mapped_source=pinned_source(0x0387B7D0)
    for needle in ("uVar18 = 1;","uVar18 = 3;","FUN_03889a40(uVar15,&local_f8)",
        "FUN_03889280(uVar15,&local_f8)","FUN_03889440(uVar15,&local_f8)",
        "local_e0 = CONCAT44(local_e0._4_4_,5)",
        "*(undefined1 *)(*(long *)(lVar19 + 0x68) + 0x26d) = 0;",
        "*(undefined8 *)(lVar19 + 8) = uVar15;"):
        assert needle in mapped_source, f"V61 mapped consumer {needle}"
    queue_rows=[
        {"entry_va":"0x03889280","storage":"second pool","list_head":"0x130","count":"0x140","free_head":"0x148","capacity":"0x158","lock":"0x218","record_copy":True,"runtime_verified":False},
        {"entry_va":"0x03889A40","storage":"third pool","list_head":"0x160","count":"0x170","free_head":"0x178","capacity":"0x188","lock":"0x218","record_copy":True,"runtime_verified":False},
        {"entry_va":"0x03889440","storage":"single record","list_head":"","count":"","free_head":"","capacity":"","lock":"0x218","record_copy":True,"runtime_verified":False}]
    early_event_rows=[
        {"mapped_event":0,"internal_event":"1; optional 5 fanout","condition":"ordinary path; early local-key special path may latch status","destination":"second/third pool or single record"},
        {"mapped_event":1,"internal_event":"3; optional 5 fanout","condition":"nonlocal key ordinary branch; separate local/status paths","destination":"second/third pool or single record"},
        {"mapped_event":2,"internal_event":"not established","condition":"conditional status latch or clear Child+26d and refresh Root+60+8","destination":"state update; clear special-record flag"}]
    for row in early_event_rows: row["runtime_verified"]=False
    transport.update({"network_session_callback_map_source":"pinned_nso_rodata",
        "network_session_callback_map_mapper_refs":mapper_refs,
        "network_session_callback_map_elf_crosscheck_available":callback_map_elf_raw is not None,
        "network_session_event_queue_rows":queue_rows,
        "network_session_early_event_rows":early_event_rows,
        "network_session_queue_overflow_safe_proven":False,
        "network_session_airport_lifecycle_proven":False})
    print("V61 queue summary:",json.dumps({"queues":queue_rows,"early_events":early_event_rows},sort_keys=True))
    # V62: independently audited V61 artifact; keep numeric mapping separate from event semantics.
    assert callback_map_values==(0,1,2,10,2,10,10,10,10,10,10,4,5,4,5,4,5,6,7,6,7,10,10,10,9)
    assert sha(callback_map_raw)=="e7be4c638fc2246a0c776270239571f0d0d3dae3f4e5318d0ccdee9ecef83773"
    for address,expected in ((0x0387A14C,"1f600071"),(0x0387A154,"a8000054"),
        (0x0387A158,"e84800f0"),(0x0387A15C,"08710d91"),(0x0387A160,"08d960b8"),
        (0x0387A168,"48018052"),(0x0387A178,"96050094"),
        (0x03884808,"769e40f9"),(0x0388480C,"68c20491"),(0x0388481C,"d5a201d1"),
        (0x03884824,"df7e00a9"),(0x0388482C,"684241b9"),(0x03884834,"684201b9"),
        (0x03884838,"68a640f9"),(0x0388483C,"a80200f9"),(0x03884840,"75a600f9"),
        (0x03884850,"d70640f9"),(0x0388485C,"85040094"),
        (0x038892A8,"a84241b9"),(0x038892AC,"a95a41b9"),(0x038892C8,"a9a600f9"),
        (0x03889340,"a84201b9"),(0x03889348,"f8031faa"),(0x03889358,"09230079"),
        (0x03889A68,"a87241b9"),(0x03889A6C,"a98a41b9"),(0x03889A88,"a9be00f9"),
        (0x03889B00,"a87201b9"),(0x03889B08,"f8031faa"),(0x03889B18,"09230079"),
        (0x03889478,"88ce00f9"),(0x03889484,"88aa01b9")):
        actual=code[address-BASE-start:address-BASE-start+4].hex()
        assert actual==expected, f"V62 anchor {address:#x}: {actual} != {expected}"
    drain_source=pinned_source(0x038847A0)
    for needle in ("FUN_03885a70(param_1,plVar11);",
        "*(int *)(param_1 + 0x28) = (int)param_1[0x28] + -1;",
        "*plVar11 = param_1[0x29];","param_1[0x29] = (long)plVar11;",
        "*(int *)(param_1 + 0x22) = (int)param_1[0x22] + -1;",
        "param_1[0x23] = (long)plVar11;",
        "*(int *)(param_1 + 0x2e) = (int)param_1[0x2e] + -1;",
        "param_1[0x2f] = (long)plVar11;",
        "((int)plVar11[-10] != 3)","FUN_0388d4f0(param_1[0x1f]);"):
        assert needle in drain_source, f"V62 drain source: {needle}"
    pool_drain_rows=[
        {"pool":"second","consumer":"0x038847A0","head":"0x130/0x138","count":"0x140","free_head":"0x148",
            "record_link_offset":"0x68","policy":"dispatch 03885a70 then unlink and recycle each traversed record","runtime_verified":False},
        {"pool":"first","consumer":"0x038847A0","head":"0x100/0x108","count":"0x110","free_head":"0x118",
            "record_link_offset":"0x68","policy":"conditional virtual dispatch or matching tuple cleanup except type3","runtime_verified":False},
        {"pool":"third","consumer":"0x038847A0","head":"0x160/0x168","count":"0x170","free_head":"0x178",
            "record_link_offset":"0x68","policy":"conditional full tuple match cleanup","runtime_verified":False}]
    pool_drain_body=window(0x038847A0-BASE,0,0x12B0)
    pool_drain_stores=[]
    for ins in pool_drain_body:
        decoded=scalar_unsigned_store(int.from_bytes(bytes.fromhex(ins["bytes"]),"little"))
        if decoded is not None and decoded[0] in (0x110,0x118,0x140,0x148,0x170,0x178):
            pool_drain_stores.append({"site_va":ins["va"],"bytes":ins["bytes"],"operands":ins["operands_rva"],
                "offset":hex(decoded[0]),"base_register":decoded[2],"object_provenance_proven":False})
    transport.update({"network_session_callback_map_values_static_verified":True,
        "network_session_pool_drain_rows":pool_drain_rows,
        "network_session_pool_drain_body":pool_drain_body,
        "network_session_pool_drain_store_candidates":pool_drain_stores,
        "network_session_second_pool_recycle_static_verified":True,
        "network_session_full_pool_null_path_static_verified":True,
        "network_session_queue_overflow_runtime_verified":False})
    print("V62 drain summary:",json.dumps({"stores":pool_drain_stores,"map":callback_map_values},sort_keys=True))
    # V63: pin V62 artifact prefixes; branch-specific evidence, not a full event enum.
    for address,expected in (
        (0x03885F78,"8d0a40f9"),(0x03885F80,"e8a6c0a9"),(0x03885FAC,"803201f9"),
        (0x03885FBC,"8c1640f9"),(0x03885FF0,"6b3140f9"),(0x03885FF4,"6b0540f9"),
        (0x03886000,"807e40f9"),(0x03886008,"42008052"),(0x03886010,"080940f9"),
        (0x03886014,"00013fd6"),(0x0388601C,"351d0094"),
        (0x038867BC,"081440f9"),(0x038867C8,"090840f9"),(0x03886824,"88864039"),
        (0x03886840,"09010239"),(0x03886848,"094108f8"),
        (0x0388754C,"b37e40f9"),(0x03887554,"2b8c48f8"),(0x03887590,"8c440094"),
        (0x03887598,"7f4600f9"),(0x0388759C,"7f220179"),(0x038875A0,"688200b9"),
        (0x038875AC,"68320179"),(0x038875B4,"686a0239"),(0x038875C0,"7f9200f9"),
        (0x03887AB8,"007c40f9"),(0x03887ADC,"08604239"),(0x03887AE8,"08644239"),
        (0x03887B50,"410a40f9"),(0x03887B68,"41664039"),(0x03887B9C,"500a40b9"),
        (0x03887EA4,"e71b0094"),(0x03887EAC,"00000012"),
        (0x03884ABC,"681201b9"),(0x03884AC8,"758e00f9"),(0x038852EC,"6a1201b9"),
        (0x038852F8,"698e00f9"),(0x03885390,"6a7201b9"),(0x0388539C,"69be00f9")):
        actual=code[address-BASE-start:address-BASE-start+4].hex()
        assert actual==expected, f"V63 anchor {address:#x}: {actual} != {expected}"
    event_handler_rows=[
        {"entry_va":"0x03885F40","slot":"0x278","internal_event":"0/1/2","site_va":"0x03886014",
            "branch_effect":"when Child+28 tuple matches event or Root+60+8 key matches, call Manager+10 with requested state 2 then rebuild",
            "full_handler_proven":False,"runtime_verified":False},
        {"entry_va":"0x038867A0","slot":"0x280","internal_event":"0/1","site_va":"0x03886840",
            "branch_effect":"both Child identity tuples and event tuple equal, event+21 zero, latch Root+30+80=1/+84=9 if not latched",
            "full_handler_proven":False,"runtime_verified":False},
        {"entry_va":"0x038874E0","slot":"0x288","internal_event":"3","site_va":"0x03887598",
            "branch_effect":"when Child+28 tuple differs and manager local tuple matches, call 038987c0 then clear local Key/pair and write state 6",
            "full_handler_proven":False,"runtime_verified":False},
        {"entry_va":"0x03887AA0","slot":"0x290","internal_event":"3","site_va":"0x03887B9C",
            "branch_effect":"nonzero identity tuple lookup including local fallback; loads matched record state",
            "full_handler_proven":False,"runtime_verified":False},
        {"entry_va":"0x03887E88","slot":"0x2a0","internal_event":"5","site_va":"0x03887EA4",
            "branch_effect":"copy event tuple into stack and call 0388ee40, return bit0",
            "full_handler_proven":True,"runtime_verified":False}]
    pool_recycle_sites=[
        {"pool":"second","count_store":"0x03884834","free_head_store":"0x03884840","condition":"dispatch traversal"},
        {"pool":"first","count_store":"0x03884ABC","free_head_store":"0x03884AC8","condition":"conditional dispatch/removal"},
        {"pool":"first","count_store":"0x038852EC","free_head_store":"0x038852F8","condition":"matching tuple except type3"},
        {"pool":"third","count_store":"0x03885390","free_head_store":"0x0388539C","condition":"matching tuple"}]
    for row in pool_recycle_sites: row["runtime_verified"]=False
    handler_windows=[]
    # Bounds are adjacent known entry candidates, not claimed function extents.
    for entry,stop in ((0x03885F40,0x038867A0),(0x038867A0,0x038874E0),
                       (0x038874E0,0x03887AA0),(0x03887AA0,0x03887CA0),(0x03887E88,0x03887EC0)):
        rows=window(entry-BASE,0,stop-entry)
        handler_windows.append({"entry_va":va(entry-BASE),"end_exclusive_va":va(stop-BASE),
            "instructions":rows,"function_boundary_proven":False,
            "direct_edges":[{"site_va":i["va"],"target_va":va(t),"kind":i["mnemonic"]} for i in rows
                if (t:=direct(int.from_bytes(bytes.fromhex(i["bytes"]),"little"),int(i["rva"],16))) is not None],
            "indirect_calls":[i for i in rows if i["mnemonic"] in ("blr","br")],
            "store_candidates":[i for i in rows if i["mnemonic"].startswith(("str","stur","stp"))]})
    transport.update({"network_internal_event_handler_rows":event_handler_rows,
        "network_internal_event_handler_windows":handler_windows,
        "network_session_pool_recycle_site_rows":pool_recycle_sites,
        "network_session_all_three_pool_recycle_sites_static_verified":True,
        "network_internal_event_state2_branch_static_verified":True,
        "network_internal_event_local_state6_branch_static_verified":True,
        "network_internal_event_airport_semantics_proven":False})
    print("V63 internal event summary:",json.dumps({"handlers":event_handler_rows,"recycle_sites":pool_recycle_sites},sort_keys=True))
    if len(handler_rows) != 7:
        raise ValueError("handler descriptor count mismatch")
    if len(extension_append_rows) != 7:
        raise ValueError("extension append count mismatch")
    if len(extension_vtables) != 6:
        raise ValueError("extension vtable evidence count mismatch")
    if len(relative_rows) != 39:
        raise ValueError("relative registry count mismatch")
    if collections.Counter(x["registry"] for x in registry_prefix) != {"fixed": 157, "variable": 120}:
        raise ValueError("registry prefix count mismatch")
    registry_evidence = {"registration_anchors_verified": len(REGISTRY_REGISTRATION_ANCHORS),
        "fixed_capacity": 300, "variable_capacity": 320, "prefix_rows": registry_prefix,
        "relative_rows": relative_rows, "dynamic_owner_rows": owner_rows,
        "variable_extension_seed_objects": seed_objects, "extension_list_complete_proven": False,
        "variable_extension_vtable_rows": extension_vtables,
        "variable_extension_append_rows": extension_append_rows,
        "variable_extension_append_max": len(extension_append_rows),
        "variable_extension_live_count_proven": False,
        "registered_handler_descriptors": handler_rows,
        "registered_handler_secondary_rows": secondary_rows,
        "registered_handler_member_adapter_rows": adapter_rows,
        "action_message_registration": action_message_registration,
        "third_registry_evidence": third_evidence,
        "member_adapter_unique_bytes_verified": len(set(adapter_targets))*len(adapter_bytes),
        "receive_unique_body_bytes_verified": sum(len(bytes.fromhex(v[0])) for v in receive_bodies.values()),
        "fixed_extension_list_evidence": fixed_list_evidence,
        "complete_registry_proven": False, "runtime_ids_proven": False,
        "limitations": "Source-derived ordered object expressions, conditional on count=0 and capacity. Remaining dynamic and conditional groups unresolved; no live handler or wire ID proof."}
    peer_source = pinned_source(0x01C93BA0)
    for needle in ("FUN_01c939d8(param_1)", "FUN_01c94580(param_1)", "param_1 + 0x224",
                   "param_1[3] = param_1[0x24]", "param_1[0x1f] = param_1[0x40]",
                   "*plVar24 = lVar11", "param_1 + 0x23"):
        if needle not in peer_source:
            raise ValueError("peer lifecycle source mismatch")
    peer_caller = pinned_source(0x01CA4B40)
    peer_predicate = pinned_source(0x01C950BC)
    if not all(x in peer_caller for x in ("FUN_01c93ba0(*(undefined8 *)(param_1 + 0xf88))",
        "FUN_01c950bc(*(undefined8 *)(param_1 + 0xf88))", "0x2078", "0xf80")):
        raise ValueError("peer caller mismatch")
    for i in range(8):
        if any(f"param_1 + {offset:#x}" not in peer_predicate for offset in
               (0x120+i*0x20, 0x128+i*0x20, 0x18+i*0x20, 0x20+i*0x20)):
            raise ValueError("peer predicate mismatch")
    pending_alias_candidates = []
    for addr, obj in ((0x00AD8904, "lVar19"), (0x01189040, "lVar13")):
        src = pinned_source(addr)
        if any(f"({obj} + {offset}) = {value};" not in src for offset, value in (("0x220", 2), ("0x224", 1))):
            raise ValueError("pending alias candidate mismatch")
        pending_alias_candidates.append({"source_va": hex(addr), "object_alias_proven": False})
    report = {
        "schema": "acnh303-pickup-xrefs-v63", "build_id": BUILD,
        "source_commit": "6cd2e7bb29635493683c3f41d4051fad9d3eaa22",
        "elf_sha256": ELF_SHA, "nso_sha256": NSO_SHA, "matched_text_bytes": len(code),
        "targets": [{"va": va(a), "role_candidate": targets[a], "inbound": inbound[a]} for a in targets],
        "focus": focus, "decompiler_refs": source_refs, "runtime_verified": False,
        "cache_page": {"page_va": va(CACHE_PAGE_VA - BASE),
                       "candidate_globals": [va(x - BASE) for x in CACHE_GLOBALS],
                       "adrp_candidates": cache_page_refs,
                       "cache_invalidation_proven": False,
                       "limitations": "Page-level ADRP references only; no register dataflow or exact global attribution."},
        "known_direct_edges_verified": len(EXPECTED_EDGES),
        "pickup_post_call_branch_verified": True,
        "caller_windows": caller_windows,
        "field_dispatch_sites_verified": len(actual_dispatch_sites),
        "actor_instruction_anchors_verified": len(ACTOR_INSTRUCTION_ANCHORS),
        "field_record_producer_proven": False,
        "actor_store_candidates": actor_store_refs,
        "actor_copy_sites_verified": len(COPY_SITES),
        "state_table": {"page_refs": state_page_refs, "adjacent_address_refs": state_address_refs,
                        "complete_writers_proven": False},
        "relative_pointer_candidates": relative_refs,
        "function_address_candidates": function_address_refs,
        "setter_call_evidence": setter_evidence,
        "registration_windows": registration_windows,
        "registration_anchors_verified": len(REGISTRATION_ANCHORS),
        "registration_address_store_proven": True,
        "player_action_registry": action_rows,
        "player_action_adapter_slots": adapter_slots,
        "player_action_adapter_phase_mapping_proven_static": True,
        "controller_phase_anchors_verified": len(CONTROLLER_PHASE_ANCHORS),
        "pickup_phase_windows": pickup_phase_windows,
        "pickup_flag_evidence": flag_evidence,
        "action_message_enqueue_not_delivery": True,
        "enqueue_callsite_classification": {"rows": enqueue_rows, "length_counts": dict(sorted(length_counts.items())),
                                           "unresolved": len(enqueue_rows)-sum(length_counts.values()),
                                           "complete_dataflow_proven": False},
        "send_queue_drain_proven": False,
        "message_handler_evidence": message_handler_evidence,
        "net_init_evidence": net_init_evidence,
        "registry_prefix_evidence": registry_evidence,
        "peer_update_commit_source_confirmed": True,
        "peer_mismatch_predicate_source_confirmed": True,
        "pending_alias_candidates": pending_alias_candidates,
        "pending_flag_writers_complete": False,
        "peer_identity_lifecycle_runtime_verified": False,
        "receive_to_action_message_proven": False,
        "raw_value_candidates": raw_value_refs,
        "state_writer_anchors_verified": len(STATE_WRITER_ANCHORS),
        "actor_source_anchors_verified": len(ACTOR_SOURCE_ANCHORS),
        "indirect_dispatch_proven": False,
        "recipient_identity_proven": False, "field_removal_proven": False,
        "collection_proven": False,
        "limitations": "Direct B/BL only; bounded linear windows may cross functions; stores and calls do not prove reachability, actor identity, mutation ownership, synchronization or persistence."
    }
    out.mkdir(parents=True, exist_ok=True)
    with (out/"player_action_registry.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(action_rows[0]))
        writer.writeheader()
        writer.writerows(action_rows)
    with (out/"enqueue_callsite_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(enqueue_rows[0]))
        writer.writeheader()
        writer.writerows(enqueue_rows)
    with (out/"message_registry_prefix_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(registry_prefix[0]))
        writer.writeheader()
        writer.writerows(registry_prefix)
    with (out/"message_registry_relative_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(relative_rows[0]))
        writer.writeheader()
        writer.writerows(relative_rows)
    with (out/"message_registry_extension_vtables.csv").open("w", encoding="utf-8", newline="") as f:
        rows = [{k: v for k, v in row.items() if k not in ("callback_window", "relocation")} for row in extension_vtables]
        writer = csv.DictWriter(f, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    with (out/"message_registry_extension_append_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(extension_append_rows[0]))
        writer.writeheader()
        writer.writerows(extension_append_rows)
    with (out/"message_registry_handler_descriptors.csv").open("w", encoding="utf-8", newline="") as f:
        rows = [{k: v for k, v in row.items() if k not in ("primary_vptr_pointer_evidence", "receive_slot", "internal_callback_window")} |
                {"receive_target_va": row["receive_slot"]["target_va"] if row["receive_slot"] else None,
                 "receive_target_in_text": bool(row["receive_slot"] and row["receive_slot"]["target_in_text"])}
                for row in handler_rows]
        writer = csv.DictWriter(f, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    with (out/"message_registry_secondary_dispatch_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        rows = [{k: v for k, v in row.items() if k != "secondary_slot"} |
                {"secondary_slot_va": row["secondary_slot"]["slot_va"],
                 "secondary_target_va": row["secondary_slot"]["target_va"],
                 "secondary_target_in_text": row["secondary_slot"]["target_in_text"]} for row in secondary_rows]
        writer = csv.DictWriter(f, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    with (out/"message_registry_shared_list_slots.csv").open("w", encoding="utf-8", newline="") as f:
        rows = [{k: v for k, v in row.items() if k != "slot"} |
                {"slot_va": row["slot"]["slot_va"], "target_va": row["slot"]["target_va"],
                 "target_in_text": row["slot"]["target_in_text"]} for row in shared_slots]
        writer = csv.DictWriter(f, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    with (out/"message_registry_member_adapters.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(adapter_rows[0]))
        writer.writeheader()
        writer.writerows(adapter_rows)
    with (out/"message_registry_third_prefix.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(third_prefix[0]))
        writer.writeheader()
        writer.writerows(third_prefix)
    with (out/"message_registry_third_extension.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(third_extension[0]))
        writer.writeheader()
        writer.writerows(third_extension)
    with (out/"message_registry_transfer_business.csv").open("w", encoding="utf-8", newline="") as f:
        rows = [{k: v for k, v in row.items() if k != "business_slot"} |
                {"business_target_va": row["business_slot"]["target_va"],
                 "business_target_in_text": row["business_slot"]["target_in_text"]} for row in transfer_business_rows]
        writer = csv.DictWriter(f, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    with (out/"message_registry_transfer_data_consumers.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(transfer_data_rows[0]))
        writer.writeheader()
        writer.writerows(transfer_data_rows)
    with (out/"message_registry_my_design_formats.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(design_rows[0]))
        writer.writeheader()
        writer.writerows(design_rows)
    with (out/"message_registry_action_descriptors.csv").open("w", encoding="utf-8", newline="") as f:
        rows = [{k:v for k,v in r.items() if k not in ("receive_slot","aux_slot")} |
                {"receive_target_va": r["receive_slot"]["target_va"], "aux_target_va": r["aux_slot"]["target_va"]}
                for r in action_descriptor_rows]
        writer = csv.DictWriter(f, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    with (out/"message_registry_action_sender_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        rows = [{k:v for k,v in r.items() if k != "pointer_relocation"} for r in action_sender_rows]
        writer = csv.DictWriter(f, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    with (out/"message_registry_action_receivers.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(action_receive_rows[0]))
        writer.writeheader()
        writer.writerows(action_receive_rows)
    with (out/"message_registry_action_payload_fields.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(action_payload_fields[0]))
        writer.writeheader()
        writer.writerows(action_payload_fields)
    with (out/"message_registry_action_subtype_jumps.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(subtype_jump_rows[0]))
        writer.writeheader()
        writer.writerows(subtype_jump_rows)
    with (out/"player_state_param_crosscheck.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(state_crosscheck_rows[0]))
        writer.writeheader()
        writer.writerows(state_crosscheck_rows)
    with (out/"player_pickup_lifecycle_evidence.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(lifecycle_rows[0]))
        writer.writeheader()
        writer.writerows(lifecycle_rows)
    with (out/"player_inventory_layout_evidence.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(inventory_layout_rows[0]))
        writer.writeheader()
        writer.writerows(inventory_layout_rows)
    with (out/"player_acquisition_field_paths.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(field_path_rows[0]))
        writer.writeheader()
        writer.writerows(field_path_rows)
    with (out/"player_field_record_producer.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(field_producer_rows[0]))
        writer.writeheader()
        writer.writerows(field_producer_rows)
    with (out/"message_registry_field_transport_slots.csv").open("w", encoding="utf-8", newline="") as f:
        rows = [{"group":r["group"],"vptr_va":r["vptr_va"],"slot_offset":r["slot_offset"],
            "slot_va":r["slot"]["slot_va"],"target_va":r["slot"]["target_va"],
            "target_in_text":r["slot"]["target_in_text"],"runtime_verified":False} for r in field_transport_slots]
        writer = csv.DictWriter(f,fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    with (out/"player_field_action_slot_initialization.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(field_action_slot_rows[0]))
        writer.writeheader()
        writer.writerows(field_action_slot_rows)
    with (out/"player_field_action_slot_bindings.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(field_binding_rows[0]))
        writer.writeheader()
        writer.writerows(field_binding_rows)
    with (out/"player_field_action_callback_dispatch.csv").open("w", encoding="utf-8", newline="") as f:
        rows = [{k:v for k,v in r.items() if k != "relocation"} for r in field_callback_dispatch_rows]
        writer = csv.DictWriter(f,fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    with (out/"player_field_group_zero_virtual_slots.csv").open("w", encoding="utf-8", newline="") as f:
        rows = [{k:v for k,v in r.items() if k!="slot"} |
            {"target_va":r["slot"]["target_va"],"target_in_text":r["slot"]["target_in_text"]} for r in group_zero_type_rows]
        writer = csv.DictWriter(f,fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    with (out/"player_field_factory_callsites.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(factory_site_rows[0]))
        writer.writeheader()
        writer.writerows(factory_site_rows)
    with (out/"player_field_group_zero_wire_layout.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(field_wire_rows[0]))
        writer.writeheader()
        writer.writerows(field_wire_rows)
    with (out/"player_field_handler_dispatch.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(field_handler_dispatch_rows[0]))
        writer.writeheader()
        writer.writerows(field_handler_dispatch_rows)
    with (out/"player_field_type_switches.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(field_switch_rows[0]))
        writer.writeheader()
        writer.writerows(field_switch_rows)
    with (out/"player_field_record_layout.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(field_record_rows[0]))
        writer.writeheader()
        writer.writerows(field_record_rows)
    with (out/"player_field_coordinate_aux_records.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(coordinate_rows[0]))
        writer.writeheader()
        writer.writerows(coordinate_rows)
    with (out/"player_field_session_object_mapping.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(identity_mapping_rows[0]))
        writer.writeheader()
        writer.writerows(identity_mapping_rows)
    with (out/"player_record_banks.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(player_bank_rows[0]))
        writer.writeheader()
        writer.writerows(player_bank_rows)
    with (out/"player_record_lifecycle_fields.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(player_record_lifecycle_rows[0]))
        writer.writeheader()
        writer.writerows(player_record_lifecycle_rows)
    with (out/"player_subplayer_lifecycle.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(subplayer_lifecycle_rows[0]))
        writer.writeheader()
        writer.writerows(subplayer_lifecycle_rows)
    with (out/"player_activity_stat_fields.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(activity_stat_rows[0]))
        writer.writeheader()
        writer.writerows(activity_stat_rows)
    with (out/"player_network_member_layout.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(network_member_rows[0]))
        writer.writeheader()
        writer.writerows(network_member_rows)
    with (out/"player_network_group_paths.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(network_group_rows[0]))
        writer.writeheader()
        writer.writerows(network_group_rows)
    with (out/"player_network_root_children.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(network_root_rows[0]))
        writer.writeheader()
        writer.writerows(network_root_rows)
    with (out/"player_network_tuple_lifecycle.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(tuple_rows[0]))
        writer.writeheader()
        writer.writerows(tuple_rows)
    with (out/"player_network_member_rebuild.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(member_rebuild_rows[0]))
        writer.writeheader()
        writer.writerows(member_rebuild_rows)
    with (out/"player_network_member_cleanup.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(member_cleanup_rows[0]))
        writer.writeheader()
        writer.writerows(member_cleanup_rows)
    with (out/"player_network_member_state.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=list(member_state_rows[0]))
        writer.writeheader()
        writer.writerows(member_state_rows)
    with (out/"network_root_reference_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=["adrp_va","site_va","address_va","kind","distance_instructions","register_provenance_proven"])
        writer.writeheader()
        writer.writerows(network_root_refs)
    with (out/"network_root_68_store_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer = csv.DictWriter(f,fieldnames=["site_va","root_load_va","root_reference_va","base_register","value_register","zero_register_source","register_provenance_proven"],extrasaction="ignore")
        writer.writeheader()
        writer.writerows(network_root_store_candidates)
    with (out/"network_root_vtable_prefix_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer=csv.DictWriter(f,fieldnames=list(root_vtable_rows[0]))
        writer.writeheader()
        writer.writerows(root_vtable_rows)
    with (out/"network_root_method_68_store_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer=csv.DictWriter(f,fieldnames=["root_vptr","slot_offset","target_va","site_va","store_kind","base_register","value_register","zero_register_source","register_provenance_proven"])
        writer.writeheader()
        writer.writerows(root_method_store_rows)
    with (out/"network_root_lifecycle_sites.csv").open("w", encoding="utf-8", newline="") as f:
        writer=csv.DictWriter(f,fieldnames=["entry_va","site_va","slot_offset","value_register","zero_register_source","instruction_bytes","instruction_operands","register_provenance_proven","runtime_verified"],extrasaction="ignore")
        writer.writeheader()
        writer.writerows(root_lifecycle_rows)
    with (out/"network_root_register_definition_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer=csv.DictWriter(f,fieldnames=["entry_va","site_va","mnemonic","operands_rva","bytes","tracked_register_writes","control_flow_barrier","register_provenance_proven"])
        writer.writeheader()
        writer.writerows(root_register_rows)
    with (out/"network_root_lifecycle_direct_callee_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer=csv.DictWriter(f,fieldnames=["entry_va","site_va","target_va","kind","function_boundary_proven"],extrasaction="ignore")
        writer.writeheader()
        writer.writerows(root_callee_rows)
    with (out/"network_root_factory_corrections.csv").open("w", encoding="utf-8", newline="") as f:
        writer=csv.DictWriter(f,fieldnames=["entry_va","root_save_va","allocation_result_va","local_store_va","publication_va","root_offset","allocation_size","historical_root_68_candidate_disproved","runtime_verified"],extrasaction="ignore")
        writer.writeheader()
        writer.writerows(root_factory_rows)
    with (out/"network_child_publication_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer=csv.DictWriter(f,fieldnames=["site_va","bytes","operands","value_register","runtime_verified"])
        writer.writeheader()
        writer.writerows(child_publication_candidates)
    with (out/"network_child_vtable_slot_candidates.csv").open("w", encoding="utf-8", newline="") as f:
        writer=csv.DictWriter(f,fieldnames=["kind","vptr","offset","slot_va","target_va","target_in_text","runtime_dispatch_proven"],extrasaction="ignore")
        writer.writeheader()
        writer.writerows(child_slot_rows)
    with (out/"network_child_pool_layout.csv").open("w", encoding="utf-8", newline="") as f:
        writer=csv.DictWriter(f,fieldnames=list(child_pool_rows[0]))
        writer.writeheader()
        writer.writerows(child_pool_rows)
    for filename,rows,fields in (
        ("network_child_final_vtable_slots.csv",child_final_slots,
         ["offset","final_vptr","final_slot_va","final_target_va","final_target_in_text","intermediate_target_va","same_target","runtime_dispatch_proven"]),
        ("network_child_pool_corrected_layout.csv",pool_corrected_rows,list(pool_corrected_rows[0])),
        ("network_child_other_allocations.csv",child_other_allocations,list(child_other_allocations[0])),
        ("network_child_intermediate_semantics.csv",intermediate_semantics,list(intermediate_semantics[0]))):
        with (out/filename).open("w",encoding="utf-8",newline="") as f:
            writer=csv.DictWriter(f,fieldnames=fields,extrasaction="ignore")
            writer.writeheader()
            writer.writerows(rows)
    for filename,rows,fields in (
        ("network_member_manager_layout.csv",manager_rows,list(manager_rows[0])),
        ("network_member_manager_slot_prefix.csv",manager_slots,["offset","slot_va","target_va","target_in_text","class_extent_proven"]),
        ("network_final_ordinal_lookup.csv",final_ordinal_rows,list(final_ordinal_rows[0]))):
        with (out/filename).open("w",encoding="utf-8",newline="") as f:
            writer=csv.DictWriter(f,fieldnames=fields,extrasaction="ignore")
            writer.writeheader()
            writer.writerows(rows)
    for filename,rows,fields in (
        ("network_event_dispatch_slots.csv",event_dispatch_rows,["dispatcher_va","event_type","slot_offset","target_va","target_in_text","conditional_preprocessing","runtime_event_semantics_proven"]),
        ("network_event_slot_prefix.csv",event_slot_prefix,["offset","target_va","target_in_text","class_extent_proven"]),
        ("network_manager_query_roles.csv",manager_query_rows,list(manager_query_rows[0]))):
        with (out/filename).open("w",encoding="utf-8",newline="") as f:
            writer=csv.DictWriter(f,fieldnames=fields,extrasaction="ignore")
            writer.writeheader()
            writer.writerows(rows)
    for filename,rows in (
        ("network_member_record_writes.csv",member_write_rows),
        ("network_event_manager_state_dispatch.csv",state_dispatch_rows),
        ("network_child_key_sources.csv",key_source_rows)):
        with (out/filename).open("w",encoding="utf-8",newline="") as f:
            writer=csv.DictWriter(f,fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)
    for filename,rows,fields in (
        ("network_root60_slot_prefix.csv",root60_slots,["offset","slot_va","target_va","target_in_text","class_extent_proven"]),
        ("network_identity_chain.csv",identity_chain,list(identity_chain[0])),
        ("network_identity_consumers.csv",identity_consumer_rows,list(identity_consumer_rows[0]))):
        with (out/filename).open("w",encoding="utf-8",newline="") as f:
            writer=csv.DictWriter(f,fieldnames=fields,extrasaction="ignore")
            writer.writeheader()
            writer.writerows(rows)
    for filename,rows in (
        ("network_root60_key_return_paths.csv",root60_return_rows),
        ("network_root60_key_writers.csv",root60_writer_rows),
        ("network_root60_key_lookup_chain.csv",root60_lookup_rows)):
        with (out/filename).open("w",encoding="utf-8",newline="") as f:
            writer=csv.DictWriter(f,fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)
    for filename,rows in (
        ("network_session_notification_rows.csv",notification_rows),
        ("network_descriptor_propagation.csv",descriptor_rows)):
        with (out/filename).open("w",encoding="utf-8",newline="") as f:
            writer=csv.DictWriter(f,fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)
    for filename,rows in (
        ("network_session_callback_registration.csv",registration_rows),
        ("network_session_callback_map.csv",callback_map_rows),
        ("network_session_mapped_consumer.csv",consumer_rows)):
        with (out/filename).open("w",encoding="utf-8",newline="") as f:
            writer=csv.DictWriter(f,fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)
    for filename,rows in (
        ("network_session_event_queue_layout.csv",queue_rows),
        ("network_session_early_events.csv",early_event_rows)):
        with (out/filename).open("w",encoding="utf-8",newline="") as f:
            writer=csv.DictWriter(f,fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)
    with (out/"network_session_pool_drain.csv").open("w",encoding="utf-8",newline="") as f:
        writer=csv.DictWriter(f,fieldnames=list(pool_drain_rows[0]))
        writer.writeheader()
        writer.writerows(pool_drain_rows)
    with (out/"network_session_pool_drain_store_candidates.csv").open("w",encoding="utf-8",newline="") as f:
        writer=csv.DictWriter(f,fieldnames=["site_va","bytes","operands","offset","base_register","object_provenance_proven"])
        writer.writeheader()
        writer.writerows(pool_drain_stores)
    for filename,rows in (
        ("network_internal_event_handler_branches.csv",event_handler_rows),
        ("network_session_pool_recycle_sites.csv",pool_recycle_sites)):
        with (out/filename).open("w",encoding="utf-8",newline="") as f:
            writer=csv.DictWriter(f,fieldnames=list(rows[0]))
            writer.writeheader()
            writer.writerows(rows)
    (out/"pickup_xrefs.json").write_text(json.dumps(report, indent=2)+"\n", encoding="utf-8")
    summary = {"matched_text_bytes": len(code), "targets": len(targets),
               "direct_branch_candidates": sum(map(len, inbound.values())),
               "inbound_counts": {va(a): len(inbound[a]) for a in targets},
               "focus_windows": len(focus), "source_refs": len(source_refs),
               "cache_page_adrp_candidates": len(cache_page_refs),
               "known_direct_edges_verified": len(EXPECTED_EDGES),
               "cache_invalidation_proven": False,
               "pickup_post_call_branch_verified": True,
               "caller_windows": len(caller_windows),
               "field_dispatch_sites_verified": len(actual_dispatch_sites),
               "actor_instruction_anchors_verified": len(ACTOR_INSTRUCTION_ANCHORS),
               "field_record_producer_proven": False,
               "actor_store_candidates": len(actor_store_refs),
               "actor_copy_sites_verified": len(COPY_SITES),
               "state_page_candidates": len(state_page_refs),
               "state_address_candidates": len(state_address_refs),
               "relative_pointer_counts": {k: len(v) for k, v in relative_refs.items()},
               "function_address_candidates": len(function_address_refs),
               "setter_call_sites_verified": len(setter_evidence),
               "setter_argument_counts": dict(collections.Counter(x["argument_kind"] for x in setter_evidence)),
               "registration_anchors_verified": len(REGISTRATION_ANCHORS),
               "registration_address_store_proven": True,
               "player_action_registry_count": len(action_rows),
               "player_action_name_byte_matches": sum(bool(x["name_string_candidates"]) for x in action_rows),
               "player_action_callback_address_matches": sum(x["callback_address_matches"] for x in action_rows),
               "player_action_adapter_relocation_count": sum(x["relocation"] is not None for x in adapter_slots),
               "player_action_adapter_body_bytes_verified": sum(x["body_bytes_verified"] for x in adapter_slots),
               "controller_phase_anchors_verified": len(CONTROLLER_PHASE_ANCHORS),
               "pickup_phase_windows": len(pickup_phase_windows),
               "pickup_flag_anchors_verified": len(PICKUP_FLAG_ANCHORS),
               "pickup_flag_store_candidates": len(pickup_flag_store_refs),
               "mutual_exclusion_globally_proven": False,
               "action_message_enqueue_not_delivery": True,
               "enqueue_callsite_count": len(enqueue_rows),
               "enqueue_immediate_length_candidates": sum(length_counts.values()),
               "enqueue_unresolved_length_candidates": len(enqueue_rows)-sum(length_counts.values()),
               "enqueue_distinct_immediate_lengths": len(length_counts),
               "send_queue_drain_proven": False,
               "message_direct_edges_verified": len(MESSAGE_EDGES),
               "message_caller_windows": len(message_caller_windows),
               "identity_pointer_candidates": len(identity_table_pointer_candidates),
               "identity_pointer_store_candidates": sum(x["kind"] == "store" for x in identity_table_pointer_candidates),
               "identity_table_pointer_writers_complete": False,
               "net_init_anchors_verified": len(NET_INIT_ANCHORS),
               "action_message_descriptors": len(action_descriptor_rows),
               "action_sender_rows": len(action_sender_rows),
               "action_sender_matched_descriptors": sum(r["matched_descriptor_va"] is not None for r in action_sender_rows),
               "action_sender_id_candidates": [r["id_candidate"] for r in action_sender_rows],
               "action_receiver_rows": len(action_receive_rows),
               "action_receiver_adapter_bytes_verified": action_message_registration["unique_receiver_adapter_bytes_verified"],
               "action_subtype_direct_call_candidates": len(subtype_edges),
               "action_payload_field_candidates": len(action_payload_fields),
               "state_param_crosscheck_rows": len(state_crosscheck_rows),
               "state_param_callback_slots": len(state_crosscheck_rows)*3,
               "pickup_lifecycle_rows": len(lifecycle_rows),
               "state_param_flag_16E483F0_set_ids": flag_set_rows,
               "action_subtype_jump_targets": [r["branch_entry_va"] for r in subtype_jump_rows],
               "action_snapshot_subtype_consumer": subtype_jump_rows[4]["direct_consumer_candidate"],
               "registry_consumer_anchors_verified": len(REGISTRY_CONSUMER_ANCHORS),
               "registry_address_candidates": len(registry_address_candidates),
               "registry_registration_proven": False,
               "registry_registration_anchors_verified": len(REGISTRY_REGISTRATION_ANCHORS),
               "registry_prefix_candidates": len(registry_prefix),
               "registry_relative_candidates": len(relative_rows),
               "dynamic_registry_owners": len(owner_rows),
               "variable_extension_seed_objects": len(seed_objects),
               "variable_extension_vtable_rows": len(extension_vtables),
               "variable_extension_relocated_callbacks": sum(r["target_in_text"] for r in extension_vtables),
               "variable_extension_body_bytes_verified": sum(r["body_bytes_verified"] for r in extension_vtables),
               "variable_extension_append_max": len(extension_append_rows),
               "registered_handler_descriptors": len(handler_rows),
               "registered_handler_receive_targets": sum(bool(r["receive_slot"] and r["receive_slot"]["target_in_text"]) for r in handler_rows),
               "registered_handler_receive_target_map": [{"owner": r["owner"], "relative_index": r["relative_index"], "target": r["receive_slot"]["target_va"] if r["receive_slot"] else None} for r in handler_rows],
               "unique_receive_wrapper_bodies": len(receive_bodies),
               "receive_unique_body_bytes_verified": sum(len(bytes.fromhex(v[0])) for v in receive_bodies.values()),
               "secondary_dispatch_target_map": [{"owner": r["owner"], "relative_index": r["relative_index"], "target": r["secondary_slot"]["target_va"]} for r in secondary_rows],
               "shared_extension_global_storage_proven_static": True,
               "shared_list_slot_candidates": len(shared_slots),
               "member_adapter_unique_bytes_verified": len(set(adapter_targets))*len(adapter_bytes),
               "member_adapter_rows": len(adapter_rows),
               "known_seed_fixed_append_max": 0,
               "shared_list_no_op_slots": sum(r["classification"] == "no_op" for r in shared_behavior_rows),
               "other_registry_single_append_max": 1,
               "third_registry_capacity": 48,
               "third_registry_prefix_slots": len(third_prefix),
               "third_registry_seed_append_max": len(third_extension),
               "third_registry_large_body_bytes_verified": len(third_large_body),
               "third_registry_global_target": third_evidence["registry_global_pointer"]["target_va"],
               "third_registry_begin_target": third_evidence["large_owner_begin_slot"]["target_va"],
               "third_registry_complete_target": third_evidence["large_owner_complete_slot"]["target_va"],
               "transfer_wrapper_bytes_verified": sum(r["wrapper_body_bytes_verified"] for r in transfer_business_rows),
               "transfer_business_targets": {r["phase"]: r["business_slot"]["target_va"] for r in transfer_business_rows},
               "transfer_v24_body_bytes_verified": sum(n for _, _, n in transfer_v24_bodies),
               "transfer_data_sizes": [r["data_size_source"] for r in transfer_data_rows],
               "other_transfer_adapter_target": other_descriptor["complete_adapter_slot"]["target_va"],
               "other_seed_transfer_descriptor": {k: third_evidence["other_seed_transfer_descriptor"][k] for k in ("primary_vptr_va", "internal_callback_candidate")},
               "shared_list_slot_target_map": [{"owner": r["owner"], "offset": r["vtable_offset"], "target": r["slot"]["target_va"]} for r in shared_slots],
               "fixed_extension_consumers": len(fixed_list_consumers),
               "fixed_extension_global_relocations": len(fixed_list_relocations),
               "variable_extension_no_op_callbacks": sum(r["body_classification"] == "no_op" for r in extension_vtables),
               "variable_extension_callback_targets": {r["owner"]: r["callback_va"] for r in extension_vtables},
               "pending_alias_candidates": len(pending_alias_candidates),
               "peer_update_commit_source_confirmed": True,
               "receive_to_action_message_proven": False,
               "raw_value_candidates": len(raw_value_refs),
               "state_writer_anchors_verified": len(STATE_WRITER_ANCHORS),
               "actor_source_anchors_verified": len(ACTOR_SOURCE_ANCHORS),
               "indirect_dispatch_proven": False,
               "runtime_verified": False, "collection_proven": False}
    (out/"pickup_summary.json").write_text(json.dumps(summary, indent=2)+"\n", encoding="utf-8")
    print(json.dumps(summary, indent=2))

if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--root", type=Path)
    p.add_argument("--out", type=Path)
    p.add_argument("--selftest", action="store_true")
    args = p.parse_args()
    if args.selftest:
        selftest()
    else:
        if args.root is None or args.out is None:
            p.error("--root and --out required")
        run(args.root.resolve(), args.out)
